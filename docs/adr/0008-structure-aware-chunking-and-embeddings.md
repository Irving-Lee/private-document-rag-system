# ADR-0008: Structure-aware chunking, context headers and embedding defaults

- Status: Accepted (2026-12-20, Phase 4)
- Date: 2026-12-20
- Supersedes: [ADR-0005](0005-chunking-strategy.md) (fixed-size windows)

## Context

Vault's documents are leases, policies, contracts and letters, all with structure: titles, "Section 7" / "Article 5" headings, numbered clauses ("12.3 Subletting"), lists and tables. A fixed 1000-character window cuts clauses mid-sentence and gives each chunk no idea where it came from. A chunk such as "The tenant shall not…" is meaningless to an embedding model without "Lease Agreement › Clause 12 › Subletting".

Embeddings also make the chunking choice expensive to reverse: changing how chunks are built after embedding means re-embedding the whole corpus. Vault §6.3 therefore recommends structure-aware chunking with a context header before the first embedding.

## Decisions

### D1 – Chunking

Replace the fixed window with structure-first splitting, in `PrivateRag.Application/Chunks`:

1. `StructureParser` turns the page-joined text into blocks with half-open offsets: headings (Markdown `#`, underlined titles, `Section|Article|Clause|Part|Chapter|Schedule N`, numbered clauses, ALL-CAPS lines), paragraphs, list runs and table rows (lines starting with `|`).
2. A section stack (by heading level; numbered clauses get level = number of dot components) yields a section path per block, for example `Lease Agreement › Clause 12 › Subletting`.
3. Blocks are packed greedily up to `Chunking:TargetSize` (2 000 characters ≈ 500 tokens), never past `Chunking:MaxSize` (2 400) once content is present. A heading is never left alone at the end of a chunk; heading-only chunks are merged into the next content.
4. Oversized blocks are split on sentence boundaries, then word boundaries, then raw characters. A split never falls between the two halves of a UTF-16 surrogate pair.
5. Adjacent chunks overlap by `Chunking:OverlapSize` (200 characters, 10%), starting at a sentence boundary; overlap is skipped when the next chunk starts with a heading. A trailing chunk smaller than `Chunking:MinSize` (1 000) is merged into its predecessor when the result fits `MaxSize`.
6. Every chunk keeps its half-open offsets into the source text and its page range (`PageMap`), so citations stay exact. `TokenCount` is an estimate (`length / 4`) until the embedding model's tokenizer is wired in.

### D2 – Context header

Each chunk gets a context header `Title › Section path`. The title is the file name without extension, followed by the document type unless it is `Other` (e.g. `lease (Lease)`); the section path comes from the chunker. When the section path already starts with the document's title heading, only the section path is used, so the title is not repeated (`lease (Lease) › Lease Agreement › Clause 3. Late fees`). The header is embedded together with the chunk text (`header + "\n\n" + text`) but is not shown in citations. It is stored in `document_chunks.context_header` so the embedded input can be reproduced.

### D3 – Embedding model

Default: **`bge-m3` via Ollama** (`http://localhost:11434`), 1024 dimensions, multilingual, CPU-friendly, strong on long legal text. Gemini `gemini-embedding-001` is an opt-in alternative behind the same `IEmbeddingModel` interface; its key lives in user secrets. Embedding is off by default (`Embedding:Enabled = false`).

Implementation notes: `IEmbeddingModel` takes an `EmbeddingPurpose` (`Document` or `Query`) so Gemini can use `RETRIEVAL_DOCUMENT`/`RETRIEVAL_QUERY`; bge-m3 ignores it. Both adapters share `HttpEmbeddingModel`, which batches by `Embedding:BatchSize`, retries timeouts, 429 and 5xx with exponential backoff up to `Embedding:MaxRetries`, and treats 4xx client errors as permanent (`EmbeddingProviderException.IsTransient = false`). The Gemini key is sent in the `x-goog-api-key` header, never in the URL, and error messages never echo it. Adapter tests use a recording `HttpMessageHandler`; one live test against a real Ollama (`PRIVATERAG_OLLAMA_TEST=1`) checks that bge-m3 returns 1024-d normalised vectors and ranks a related sentence higher than an unrelated one.

### D4 – Storage

Vectors live in a separate `chunk_embeddings` table, one row per chunk per model (`chunk_id`, `model_id`, `embedding vector`, `embedded_at`), with a unique `(chunk_id, model_id)` and an HNSW index for cosine distance. An `embedding_models` table records provider, model id and dimensions. This keeps vectors for several models side by side, so the M2 evaluation harness can compare them and a model switch does not destroy the old index.

Implementation notes: the column is `vector(1024)`, because pgvector's HNSW index supports at most 2 000 dimensions; models with another size request 1 024 output dimensions (Gemini) or need a migration. `Pgvector.EntityFrameworkCore` targets EF Core 9, so `chunk_embeddings` is accessed through a small raw-SQL store on an Npgsql data source built with `Pgvector`'s `UseVector()`, and migrations run through a design-time factory on a plain connection (the vector type cannot be resolved before the extension exists).

## Consequences

- Chunks align with clauses and sections, so retrieval can return "Clause 12.3" as the citation anchor.
- The context header adds roughly 10–30 tokens per chunk; that is the price for chunks that still make sense when embedded alone.
- Parser heuristics (what counts as a heading) will be wrong on some layouts, especially PDF text with broken lines. The page text is used as-is, so poor extraction produces poor structure; the golden-question harness in M2 is where the heuristics get tuned.
- Token sizes are estimated, not measured. `MaxSize` is conservative enough that real token counts stay within bge-m3's 8 192-token limit by a wide margin.
- Because structure and header are fixed before the first embedding, a later change still requires re-embedding; the bulk re-embed endpoint and text-hash reuse keep that to changed chunks only.

Implementation notes (pipeline): the ingestion processor runs `Chunking → Embedding → Ready`; with embedding disabled it goes straight to `Ready` and `embeddedChunkCount` stays 0. Reindexing reloads the document's vectors for the current model keyed by `embedded_text_hash` before the old chunks are deleted, so unchanged chunks are copied, not re-embedded. Provider failures after the adapter's retries mark the document `Failed` ("embedding provider … unreachable, chunks kept") instead of losing the chunks. `POST /api/admin/embeddings/reindex` is loopback-only until authentication exists.
