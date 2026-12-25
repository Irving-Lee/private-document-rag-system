# Architecture

## 1. Overview

The system is a modular monolith: one ASP.NET Core API, one Next.js UI and one PostgreSQL database, all running on the user's machine. See [ADR-0001](adr/0001-modular-monolith.md) for why microservices were rejected.

```mermaid
flowchart LR
    Browser["Browser"] --> Frontend["Next.js UI<br/>localhost:3000"]
    Frontend -->|"HTTP/JSON + multipart"| Api["ASP.NET Core API<br/>localhost:5000"]
    Api -->|"write file + hash + row"| Storage[("storage/documents")]
    Api -->|"EF Core"| Db[("PostgreSQL 16<br/>host port 5433")]
    Worker["IngestionWorker<br/>(hosted service)"] -->|"dequeue"| Queue["ChannelIngestionQueue<br/>(bounded, in-memory)"]
    Api --> Queue
    Worker -->|"extract, chunk, update status"| Db
    Worker -->|"read stored file"| Storage
```

## 2. Projects and dependencies

| Project | Depends on | Contains |
|---|---|---|
| `PrivateRag.Domain` | – | `Document` aggregate, `DocumentPage`, `DocumentChunk`, `DocumentStatus`, `DocumentType`, `ExtractionMethod` |
| `PrivateRag.Application` | Domain | `IDocumentService`, `IIngestionQueue`, `IDocumentProcessor`, `ITextExtractor`, `IFileStorage`, `IDocumentChunkQueryService`, DTOs, `DocumentValidator`, `StructureParser`, `TextChunker`, `PageMap`, `ChunkingOptions`, `ContextHeaderBuilder`, `EmbeddedText`, `IEmbeddingModel`, `EmbeddingOptions`, `EmbeddingProviderException`, `IChunkEmbeddingStore`, `IEmbeddingModelRegistry`, `IEmbeddingStatusService`, `IEmbeddingReembedService`, `IQueryEmbedder`, `ISearchCandidateSource`, `SearchService`, `IChatModel`, `PromptBuilder`, `AnswerService`, `IQueryRewriter`, `QueryRewriter`, `IConversationStore`, `ConversationAnswerService`, `ChatOptions`, `ReciprocalRankFusion`, `SnippetBuilder`, `SearchOptions`, `DocumentStorageOptions`, `OcrOptions`, `IOcrEngine`, `IPdfPageRenderer`, `TableDetector`, `OcrWarning`, typed exceptions, `GoldenSet` with `MetricsMath` and `AnswerJudge` (evaluation) |
| `PrivateRag.Infrastructure` | Application | `AppDbContext` + configurations, `DocumentService`, `DocumentProcessor`, `ChannelIngestionQueue`, `DocumentTextExtractor` (hybrid text layer + OCR + tables), `DocxTextExtractor` (Word, DocumentFormat.OpenXml), `TesseractOcrEngine` + `TesseractTsvParser` + `ProcessRunner`, `PdfiumPageRenderer` (PDFtoImage), `OcrStatusService`, `LocalFileStorage`, `HttpEmbeddingModel` base with `OllamaEmbeddingModel` and `GeminiEmbeddingModel`, `ChunkEmbeddingPipeline`, `EmbeddingModelRegistry`, `EmbeddingStatusService`, `EmbeddingReembedService`, `ChunkEmbeddingStore`, `QueryEmbedder`, `PostgresSearchCandidateSource`, `OllamaChatModel`, `LlmQueryRewriter`, `NoOpQueryRewriter`, `PostgresConversationStore`, `AddSearch`, `AddChat`, DI extensions |
| `PrivateRag.Api` | all | `DocumentsController`, `DocumentChunksController`, `SearchController`, `AnswerController`, `ConversationsController`, `HealthController`, `SystemController`, `AdminEmbeddingsController`, `GlobalExceptionHandler`, `IngestionWorker`, `DatabaseHealthCheck` |

`backend/tests/PrivateRag.Evaluation` (console app, not a test project) depends on Application and Infrastructure and drives the real services over the golden set ([ADR-0012](adr/0012-rag-evaluation-harness.md)).

All projects share `Directory.Build.props` (net11.0, nullable enabled, warnings as errors) and `global.json` pins SDK 11.0.101.

## 3. Document lifecycle

`Document` is an aggregate root with a guarded state machine. Every transition goes through a method that validates the current status, so invalid transitions fail loudly instead of silently corrupting data.

| Status | Meaning | Transient |
|---|---|---|
| `Uploaded` | File and hash stored, waiting for the worker | yes |
| `Extracting` | Text extraction in progress | yes |
| `Chunking` | Splitting text into chunks | yes |
| `Embedding` | Chunks are being embedded; `chunkCount` / `embeddedChunkCount` show progress | yes |
| `Ready` | Pages, chunks and (if embedding is enabled) one vector per chunk persisted | no |
| `Failed` | Extraction or processing error; `errorMessage` set; reindex allowed | no |
| `Quarantined` | Content that must not be processed (e.g. encrypted PDF); `quarantineReason` set | no |
| `Superseded` | A newer upload with the same file name replaced this one; `supersededById` set; never searched (ADR-0018) | no |

Transitions enforced by `Document`: `Uploaded → Extracting → Chunking → Embedding → Ready` (embedding disabled: `Chunking → Ready`), `Ready|Failed → Uploaded` (reindex), `Uploaded` resume at startup, `→ Failed|Quarantined` from any transient status, and `→ Superseded` from any status when a newer version of the same file name is uploaded. `Ready` from `Embedding` requires `embeddedChunkCount == chunkCount` and records the embedding model.

## 4. Ingestion pipeline

```mermaid
sequenceDiagram
    participant UI as Next.js UI
    participant API as DocumentsController
    participant Svc as DocumentService
    participant DB as PostgreSQL
    participant Q as ChannelIngestionQueue
    participant W as IngestionWorker
    participant P as DocumentProcessor

    UI->>API: POST /api/documents (multipart)
    API->>Svc: UploadAsync(stream, fileName, length, options)
    Svc->>Svc: validate, SHA-256, store file
    alt hash already exists
        Svc->>DB: load existing document
        Svc-->>API: 200 OK (existing)
    else new document
        Svc->>DB: insert documents row (Uploaded)
        Svc->>Q: enqueue id
        Svc-->>API: 202 Accepted
    end
    Q->>W: dequeue id
    W->>P: ProcessAsync(id)
    P->>DB: Extracting, extract pages, insert document_pages
    P->>DB: Chunking, insert document_chunks
    P->>DB: Embedding, reuse vectors by text hash, embed batches, insert chunk_embeddings
    P->>DB: Ready (counts and embedding model)
    UI->>API: GET /api/documents (polled every 1.5 s while transient)
```

Details:

1. **Upload validation** (`DocumentValidator`): extension allow-list from configuration, file name length (≤ 255), non-empty file, size ≤ `DocumentStorage:MaxFileSizeBytes` (10 MB). Document type must be one of `Other, Tax, Medical, Insurance, Lease, Contract, Manual`; tags are trimmed, split on commas, limited to 20 tags of 64 characters each; `documentDate` must be `yyyy-MM-dd`.
2. **Buffering and hashing**: the stream is buffered in memory (bounded by the upload limit) so the SHA-256 hash and the file write use the same bytes.
3. **Dedupe**: a unique index on `documents.content_hash` guarantees no duplicates even under concurrent uploads; a race loser returns the winner's row.
4. **Storage**: files are written under a generated GUID name; the original name is metadata only. A write failure leaves no row behind.
5. **Queue**: `ChannelIngestionQueue` is a bounded in-memory `Channel<Guid>` (1 000 items). When full, upload fails with a retryable error. Because the queue is in-memory, the worker re-queues every document left in a transient status when the API starts.
6. **Processor**: loads the document, reads the stored file, extracts text per page (`ITextExtractor`; pages without a text layer and image files go through local OCR, Word files are read with their headings, lists and tables, and detected tables become Markdown pipe tables — see section 5), removes any partial pages/chunks from an earlier attempt, inserts pages, sets a low-confidence OCR warning when needed, builds a `PageMap` over the concatenated text, chunks, assigns page ranges and a context header (`file name (type) › section path`, or just the section path when it already starts with the document's title heading), and marks `Ready` with the page count. When embedding is enabled, the processor then moves the document to `Embedding`: vectors of the previous run whose embedded text hash matches are copied, the rest are embedded in batches, `embeddedChunkCount` is updated after each batch and the document becomes `Ready` with the model id. A provider failure (after the adapter's retries) marks it `Failed` with a clear message and keeps the chunks for inspection and reuse. Domain or format errors (including damaged or old `.doc` Word files) mark the document `Failed`; encrypted PDFs and Word files mark it `Quarantined`.
7. **Reindex**: `POST /api/documents/{id}/reindex` resets a `Ready` or `Failed` document to `Uploaded` and enqueues it again; it returns `409` while the document is transient.

## 5. Text extraction

| Extension | Method | Notes |
|---|---|---|
| `.txt`, `.md` | UTF-8 text read (BOM-aware) | Whole file is page 1 |
| `.pdf`, page with a text layer | Official `PdfPig` 0.1.16, one `ExtractedPage` per page, `ExtractionMethod.Text` | Pages with fewer than `Ocr:MinTextCharacters` (20) non-whitespace characters are OCR'd instead |
| `.pdf`, page without text / `.png`, `.jpg`, `.jpeg` | Rendered with PDFium (PDFtoImage 6.1.0) at `Ocr:RenderDpi`, read with the local Tesseract CLI (`--psm 6 tsv`), `ExtractionMethod.Ocr` | Word confidences are averaged per page (`ocr_confidence`); below `Ocr:LowConfidenceThreshold` (60) the document gets a warning but is still `Ready` |
| `.docx` | DocumentFormat.OpenXml 3.5.1, `ExtractionMethod.Text` | Heading styles become `#` headings (section paths), lists become `-`/`1.` items and Word tables become pipe tables; the whole file is page 1; old `.doc` files and damaged files fail with a clear message ([ADR-0014](adr/0014-docx-extraction.md)) |

Line endings are normalised to `\n` so stored offsets stay stable. Encrypted PDFs raise `PdfDocumentEncryptedException`, mapped to `EncryptedDocumentException` in the application layer. See [ADR-0007](adr/0007-pdf-library-pdfpig.md), [ADR-0013](adr/0013-ocr-and-table-extraction.md) and [ADR-0014](adr/0014-docx-extraction.md).

Tables (`TableDetector`) are found from word boxes (PdfPig or Tesseract TSV): lines are grouped by vertical overlap, split into cells at wide horizontal gaps, and a run of at least three column-aligned lines with the same cell count becomes a Markdown pipe table (`StructureParser` treats pipe lines as `Table` blocks and `TextChunker` keeps them whole). A page with a table is rewritten in reading order; other pages keep the text-layer text exactly as before. Tables are detected per page.

## 6. Chunking

Chunking is structure-aware (see [ADR-0008](adr/0008-structure-aware-chunking-and-embeddings.md)). `StructureParser` splits the page-concatenated text into headings, paragraphs, list runs and tables and tracks a heading stack. Headings are recognised as Markdown `#` lines, underlined lines (`===`/`---`), keyword headings (`Section 7`, `Article IV`, `Clause 12.3 – Renewal`), numbered clauses (`12.3 Subletting`, guarded against years and ordinary sentences) and short ALL-CAPS lines. Every block gets a section path such as `Lease Agreement › Clause 12. Subletting › 12.3 Subletting` (levels are dropped from the left if the path exceeds `Chunking:MaxSectionPathLength`).

`TextChunker` then packs whole blocks greedily up to `Chunking:TargetSize` characters (2000) without exceeding `Chunking:MaxSize` (2400) once a chunk has content; headings may be attached beyond that limit so a heading is never left alone at the end of a chunk. Blocks larger than `MaxSize` are split between table rows or list items first, otherwise at sentence ends, then whitespace, and finally between characters; splits never break a UTF-16 surrogate pair (emoji, CJK extension characters). Adjacent chunks overlap by up to `Chunking:OverlapSize` characters of the previous chunk's trailing sentences, except when the next chunk starts with a heading. A trailing chunk smaller than `Chunking:MinSize` is merged into its predecessor when the result stays within `MaxSize`. Each chunk records the section path of its first block and an estimated token count (`characters / Chunking:EstimatedCharsPerToken`, rounded up). These values prepare the `Title › Section path` context header that will be embedded together with the text in the embedding phase; they are not shown in citations.

Offsets are half-open `[start, end)` into the page-concatenated text; `PageMap` converts each chunk to a page range (`page_start`..`page_end`). Fixed-size windows were rejected in [ADR-0005](adr/0005-chunking-strategy.md), which ADR-0008 supersedes.

## 7. Embedding models

`IEmbeddingModel` turns chunk texts into 1 024-d L2-normalised vectors. The same interface serves documents (`EmbeddingPurpose.Document`) and future queries (`EmbeddingPurpose.Query`), so Gemini can apply its `RETRIEVAL_DOCUMENT`/`RETRIEVAL_QUERY` task types. `AddEmbedding` validates `EmbeddingOptions` at startup and registers nothing when `Embedding:Enabled` is false.

| Provider | Request | Notes |
|---|---|---|
| Ollama `bge-m3` (default) | `POST /api/embed` with `truncate: true`, `keep_alive` | Local, private, CPU-friendly. A 404 is reported as "pull the model" and not retried |
| Gemini `gemini-embedding-001` | `POST models/gemini-embedding-001:batchEmbedContents`, `outputDimensionality: 1024` | Key sent in the `x-goog-api-key` header, never in the URL; 403 is not retried |

`HttpEmbeddingModel` (shared base) splits inputs into `Embedding:BatchSize` requests, keeps input order, retries transient failures (timeouts, network errors, 429, 5xx) up to `Embedding:MaxRetries` times with exponential backoff (0.5 s, 1 s, 2 s … capped at 8 s), and rejects responses with the wrong count, wrong dimensions or non-finite values. Failures surface as `EmbeddingProviderException` with `IsTransient`, which decides whether the future worker retries later. The embedded text is `context_header + "\n\n" + text_content`; `embedded_text_hash` lets later runs skip chunks whose embedded input did not change.

`ChunkEmbeddingPipeline` runs after chunking (work items 5.1–5.4). Before the old chunks are replaced, it loads the document's vectors for the configured model keyed by hash; rebuilt chunks with the same hash reuse their vector without a provider call (reindex, or re-chunking with identical text). The rest are embedded `Embedding:BatchSize` at a time with `EmbeddingPurpose.Document`, and progress is saved after each batch so the UI can show "Embedding 12/45". The `embedding_models` row is created on first use; reusing a model id with a different provider or size is rejected. `POST /api/admin/embeddings/reindex` (loopback only) reindexes every `Ready`/`Failed` document for a model switch; old-model vectors stay.

## 8. Search

Hybrid search (Phase 5, [ADR-0009](adr/0009-hybrid-search.md)) combines two candidate lists and fuses them with Reciprocal Rank Fusion:

1. **Vector side**: `IQueryEmbedder` (Infrastructure `QueryEmbedder`) embeds the query with `EmbeddingPurpose.Query`; `PostgresSearchCandidateSource` returns the top `Search:VectorCandidates` (50) chunks by cosine distance (`<=>`) from the HNSW index.
2. **Keyword side**: `websearch_to_tsquery('english', @query)` against the generated `document_chunks.search_vector` (section path + chunk text), ranked by `ts_rank`, top `Search:KeywordCandidates` (50).
3. **Filters** (document types, tags, date range) and `Ready` documents apply to both sides; the vector side uses only vectors of the configured `Embedding:Model`.
4. **Fusion**: `score = Σ 1 / (60 + rank)` over the lists a chunk appears in; the top `top` results carry the match mode (`vector`, `keyword`, `both`) and raw scores.
5. When embedding is disabled or the provider fails (the query embedder never throws for provider errors), the response is keyword-only (`mode: "keyword"`) with a notice.

Both lists and the final chunk lookup come from `ISearchCandidateSource` (`PostgresSearchCandidateSource`, raw SQL, one round trip per step). `SearchService` (Application) does validation, fusion, mapping and snippets, so it is unit-tested without a database.

## 8a. Answers with citations

Answers (Phase 6, [ADR-0010](adr/0010-answers-with-verified-citations.md)) reuse search: `AnswerService` (Application) validates the question and `top` (1..`Chat:ContextTop`), runs `SearchService`, lets `PromptBuilder` number the passages (character budget) and builds a system + user prompt, then streams the answer from `IChatModel` (`OllamaChatModel`, Infrastructure, `POST /api/chat` with newline-delimited JSON). `PromptBuilder.ProcessAnswer` keeps only `[n]` markers that point to an offered source, renumbers them and returns the cited sources. No matching passage means no model call and the "not found" sentence. An answer that contains the "not found" sentence is treated as not found even if the model added text or citations (Phase 8; the evaluation harness showed a hedged, cited reply that was otherwise counted as an answer). `AnswerController` streams server-sent events (`delta`, `done`, `error`); `ChatUnavailableException` maps to `503`. Prompts and answers are never logged.

## 8b. Follow-up conversations

Phase 7 ([ADR-0011](adr/0011-follow-up-conversations.md)) stores conversations in PostgreSQL (`conversations`, `conversation_messages`; `PostgresConversationStore`, sources as JSON with the answer). `ConversationsController` exposes create/list/get/delete and `/ask`/`/stream`; `ConversationAnswerService` loads the conversation (404 missing, 409 at `Chat:MaxMessagesPerConversation`), builds the search query with `IQueryRewriter`: the first turn uses the question, later turns call `LlmQueryRewriter` (last 4 turns, temperature 0, own timeout) and validate the output (`QueryRewriter.Clean/Reject`: empty, too long, citations, not-found text, unchanged follow-up, dropped numbers), falling back to `follow-up + previous search query` on any failure. The answer prompt is system + the last 6 turns (`PromptBuilder.HistoryMessages`, markers stripped, 4 000 characters) + the numbered sources; citation verification is unchanged. The stream starts with `meta` (`searchQuery`, `rewritten`, `fallback`); the user and assistant messages are stored together when the answer completes. `SseWriter` frames events for both streaming controllers.

## 8c. Evaluation

Phase 8 ([ADR-0012](adr/0012-rag-evaluation-harness.md)) adds `samples/eval/` (10 synthetic documents, `golden.json` with 73 items, two baselines) and the `PrivateRag.Evaluation` console runner. It drops and recreates the schema of a dedicated database (`private_rag_eval`), runs the migrations, uploads the corpus through `IDocumentService` and `IngestionWorker`, and runs every item through `SearchService`, `AnswerService` or `ConversationAnswerService` with the real Ollama models. Relevance is "chunk from the expected document that contains the expected evidence passage"; `GoldenSet.Validate` checks every expectation against the extracted text before the run. `MetricsMath` computes Recall@1/3/8, MRR and nearest-rank percentiles; `AnswerJudge` grades faithfulness and correctness with temperature 0 and strict JSON, and deterministic required-term and refusal checks gate the result. `--retrieval-only` (used by CI) needs only `bge-m3`; `--baseline` exits 1 when a metric falls below the baseline minus its tolerance (0.05 retrieval, 0.03 answers; the retrieval tolerance absorbs the one-item variation of the approximate HNSW index). The runner pins its own chunk sizes so retrieval is measured per passage. How to run it and the current numbers: [phase-8.md](phase-8.md).

## 9. Database schema

| Table | Key columns | Indexes |
|---|---|---|
| `documents` | `id`, `original_file_name`, `stored_file_name`, `content_type`, `extension`, `file_size_bytes`, `doc_type`, `tags text[]`, `document_date`, `page_count`, `status`, `error_message`, `quarantine_reason`, `warning` (nullable, ≤ 500, low OCR confidence), `content_hash`, `created_at_utc`, `updated_at_utc`, `processed_at_utc` | PK, unique `content_hash`, GIN on `tags`, b-tree on `created_at_utc` |
| `document_pages` | `document_id`, `page_number` (composite PK), `extracted_text`, `extraction_method`, `ocr_confidence` | PK, FK cascade |
| `document_chunks` | `id`, `document_id`, `chunk_index`, `text_content`, `character_count`, `start_offset`, `end_offset`, `page_start`, `page_end`, `section_path`, `token_count`, `context_header`, `embedded_text_hash`, `created_at` | PK, unique `(document_id, chunk_index)`, FK cascade |
| `embedding_models` | `model_id` (PK), `provider`, `dimensions`, `normalization`, `created_at` | PK |
| `document_chunks.search_vector` | generated `tsvector` of `section_path` + `text_content` (`english`), outside the EF model | GIN |
| `chunk_embeddings` | `id`, `chunk_id`, `model_id`, `dimensions`, `embedding vector(1024)`, `embedded_at` | PK, unique `(chunk_id, model_id)`, FK cascade to chunks and models, HNSW `vector_cosine_ops` index (m = 16, ef_construction = 64) |
| `conversations` | `id`, `title`, `created_at`, `updated_at` | PK, b-tree on `updated_at` |
| `conversation_messages` | `id`, `conversation_id`, `position`, `role`, `content`, `search_query`, `found`, `model`, `took_ms`, `sources jsonb`, `created_at` | PK, unique `(conversation_id, position)`, FK cascade |

Migrations are `InitialSchema`, `AddPgvectorEmbeddings`, `AddEmbeddingProgress`, `AddChunkFullTextSearch`, `AddConversations` and `AddDocumentWarning`. Deleting a document removes its pages, chunks and embeddings (cascade) and then the stored file.

pgvector: the `AddPgvectorEmbeddings` migration runs `CREATE EXTENSION IF NOT EXISTS vector` before creating the table. The API's data source registers pgvector's `vector` type (`Pgvector` package, `UseVector()`), which requires the extension to exist, so migrations run through a design-time `AppDbContext` factory on a plain connection. EF Core has no pgvector type mapping (`Pgvector.EntityFrameworkCore` targets EF Core 9), so `chunk_embeddings` is outside the EF model and accessed through `ChunkEmbeddingStore` with parameterised SQL. Embeddings are fixed at 1 024 dimensions because pgvector's HNSW index supports at most 2 000 for `vector`; Gemini requests that output size explicitly.

## 10. API surface

| Method | Route | Success | Errors |
|---|---|---|---|
| `POST` | `/api/documents` | `202` new, `200` duplicate | `400` validation, `503` queue full |
| `GET` | `/api/documents` | `200` list | – |
| `GET` | `/api/documents/config` | `200` | – |
| `GET` | `/api/documents/{id}` | `200` | `404` |
| `GET` | `/api/documents/{id}/content` | `200` pages | `404` |
| `GET` | `/api/documents/{id}/chunks?skip=&take=` | `200` paged | `400` paging, `404` |
| `POST` | `/api/documents/{id}/reindex` | `202` | `404`, `409` transient |
| `DELETE` | `/api/documents/{id}` | `204` | `404` |
| `GET` | `/health/live` | `200` if the process is up | – |
| `GET` | `/health/ready` | `200`/`503` (database check) | – |
| `GET` | `/health` | `200` JSON status (kept from Phase 0) | – |
| `GET` | `/api/system/database-status` | `200` (kept from Phase 0) | – |
| `GET` | `/api/system/embedding-status` | `200` enabled, provider, model, dimensions, batch size, reachable (null when disabled) | – |
| `POST` | `/api/search` | `200` `{ mode, notice, tookMs, results }`; keyword-only fallback when the provider is down (Phase 5) | `400` invalid query, top, doc types, tags or date range |
| `GET` | `/api/search/config` | `200` semantic availability, limits (Phase 5) | – |
| `POST` | `/api/ask` | `200` answer with verified `[n]` citations, cited sources, `confidence` and `advice` (Phase 6, ADR-0016) | `400` invalid question, top or filters; `503` model disabled or unreachable |
| `POST` | `/api/ask/stream` | `200` SSE `delta`…`done` (or `error`) | `400`/`503` before the first event |
| `GET` | `/api/system/llm-status` | `200` enabled, model, endpoint, reachable (Phase 6) | – |
| `POST` | `/api/conversations` | `201` new conversation (Phase 7) | – |
| `GET` | `/api/conversations` | `200` summaries, newest first | – |
| `GET` | `/api/conversations/{id}` | `200` conversation with messages | `404` |
| `DELETE` | `/api/conversations/{id}` | `204` | `404` |
| `POST` | `/api/conversations/{id}/ask` | `200` `{ conversationId, title, notice, question, answer, processedLocally, confidence }`, follow-ups rewritten (Phase 7), advice note per message (Phase 12) | `400`, `404`, `409` full, `503` model down |
| `POST` | `/api/conversations/{id}/stream` | `200` SSE `meta`, `delta`…, `done` (or `error`) | `400`/`404`/`409`/`503` before the first event |
| `POST` | `/api/admin/embeddings/reindex` | `202` with queued count | `403` non-loopback, `409` embedding disabled |
| `GET` | `/api/system/ocr-status` | `200` OCR enabled, Tesseract available, version, languages (Phase 9, no paths) | – |

Errors use RFC 9457 ProblemDetails with `type`, `title`, `status`, `detail` and `traceId`. Typed exceptions (`DocumentValidationException`, `DocumentNotFoundException`, `DocumentConflictException`, queue-full) are mapped in `GlobalExceptionHandler`; unexpected exceptions return `500` without leaking details.

## 11. Configuration and secrets

| Setting | Where | Default |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | user secrets / environment | none (required) |
| `DocumentStorage:BasePath` | `appsettings.json` | `storage/documents` |
| `DocumentStorage:MaxFileSizeBytes` | `appsettings.json` | 10 MB |
| `DocumentStorage:AllowedExtensions` | `appsettings.json` | `.txt`, `.md`, `.pdf`, `.png`, `.jpg`, `.jpeg` |
| `Chunking:TargetSize`, `Chunking:MaxSize`, `Chunking:MinSize`, `Chunking:OverlapSize` (characters) | `appsettings.json` | 2000 / 2400 / 1000 / 200 |
| `Chunking:MaxSectionPathLength`, `Chunking:EstimatedCharsPerToken` | `appsettings.json` | 480 / 4 |
| `Ocr:Enabled`, `Ocr:ExecutablePath`, `Ocr:Languages`, `Ocr:PageSegmentationMode`, `Ocr:RenderDpi` | `appsettings.json` / environment | `true`, `tesseract`, `eng`, `6`, `200` |
| `Ocr:MinTextCharacters`, `Ocr:TimeoutSecondsPerPage`, `Ocr:MaxPages`, `Ocr:LowConfidenceThreshold` | `appsettings.json` | 20 / 120 / 300 / 60 |
| `Ocr:TableDetectionEnabled`, `Ocr:TableCellGapRatio`, `Ocr:MaxTableColumns`, `Ocr:MaxTableRows` | `appsettings.json` | `true` / 0.025 / 8 / 100 |
| `Cors:AllowedOrigins` | `appsettings.json` | `http://localhost:3000` |
| `Embedding:Enabled` | `appsettings.json` / environment | `false` |
| `Embedding:Provider`, `Embedding:Model`, `Embedding:Dimensions` | `appsettings.json` | `ollama`, `bge-m3`, `1024` |
| `Embedding:Endpoint` | `appsettings.json` | `http://localhost:11434` (Ollama) or Google's API base |
| `Embedding:BatchSize`, `Embedding:MaxRetries`, `Embedding:TimeoutSeconds`, `Embedding:KeepAlive` | `appsettings.json` | 32 / 3 / 120 / `10m` |
| `Embedding:ApiKey` | user secrets / environment | none (required for Gemini) |
| `Search:VectorCandidates`, `Search:KeywordCandidates`, `Search:RrfK`, `Search:KeywordLanguage` | `appsettings.json` | 50 / 50 / 60 / `english` |
| `Search:DefaultTop`, `Search:MaxTop`, `Search:MaxQueryLength`, `Search:SnippetLength` | `appsettings.json` | 10 / 50 / 500 / 300 |
| `Chat:*` (Phase 6: enabled, model, endpoint, timeout, retries, keep-alive, temperature, context top and characters; Phase 7: history messages and characters, rewrite on/off, rewrite timeout and history, messages per conversation) | `appsettings.json` | see [phase-7.md](phase-7.md#settings-chat-section-phase-7-additions) |
| `NEXT_PUBLIC_API_BASE_URL` | frontend `.env.local` | `http://localhost:5000` |

No secrets are stored in the repository. PostgreSQL credentials live in `.env` (git-ignored) for Docker Compose and in user secrets for the API; the Gemini key goes to user secrets too.

## 12. Frontend

The UI (`frontend/src`) is a single dashboard page composed of `ChatSection`, `SearchSection`, `DocumentsSection` and the health cards. `lib/apiClient.ts` wraps `fetch` with a base URL and a typed `ApiError` that parses ProblemDetails; `lib/api.ts`, `lib/documents.ts` and `lib/search.ts` expose health, embedding status, configuration, document and search calls. The page shows health, database and embedding cards (the latter with a live provider probe). `SearchSection` provides the query box, type/tag/date filters, result cards with document name, page range, section path, a snippet with highlighted terms and a vector/keyword/both badge, a full-chunk toggle, and a notice when results are keyword-only. `ChatSection` (Phase 7) keeps a conversation list (new, select, delete) next to the thread: streamed answers with citation chips that scroll to that answer's sources, "Searched for: …" when the query was rewritten or fell back, Stop, and reloads the thread from the server after a refresh. `lib/chat.ts` wraps the conversation endpoints and the SSE reader. `DocumentsSection` provides upload with metadata, a status table with badges ("Embedding 12/45" while vectors are written, vector count and model when ready), polling while documents are transient, page-based text preview, paged chunk inspection (section path, context header, embedded-with badge), reindex and delete, each with its own error message.

## 13. CI and quality gates

`.github/workflows/ci.yml` runs on every push and pull request to `main`:

| Job | Steps |
|---|---|
| `backend` | checkout, .NET 11.0.x SDK, `dotnet build` (Release, warnings as errors), `dotnet test` (integration tests use Testcontainers PostgreSQL 16; the live Ollama test is skipped) |
| `frontend` | checkout, Node 22 with npm cache, `npm ci`, `npm run lint`, `npm run build` |
| `evaluation` | checkout, .NET 11.0.x, `pgvector/pgvector:0.8.1-pg16` and `ollama/ollama:0.40.25` service containers, pull `bge-m3`, `--validate-only`, `--retrieval-only --baseline samples/eval/baseline-retrieval.json`, upload results artifact |

`main` is protected and requires all three jobs to pass.

## 14. Known limitations and next steps

| Area | Current state | Next step |
|---|---|---|
| Search | Hybrid search API and UI done; RRF over 50 candidates per side, no reranker ([ADR-0009](adr/0009-hybrid-search.md)) | Cross-encoder reranking, measured with the evaluation harness ([ADR-0012](adr/0012-rag-evaluation-harness.md)) |
| Answers | Answers with verified citations, local qwen2.5:7b-instruct, SSE streaming ([ADR-0010](adr/0010-answers-with-verified-citations.md)); follow-up conversations with query rewriting and fallback ([ADR-0011](adr/0011-follow-up-conversations.md)) | Retrieval is gated in CI; full answer and judge runs are local ([docs/phase-8.md](phase-8.md)); answer accuracy 0.961 and faithfulness 0.947 on the 92-item full baseline after the Phase 11 prompt tuning ([docs/phase-11.md](phase-11.md)); remaining misses are 7B refusals and unrequested extra detail; optional reranker, conversation summaries for long chats; evidence threshold, confidence, conflict rule and advice note ([ADR-0016](adr/0016-evidence-confidence-and-answer-guidance.md), [docs/phase-12.md](phase-12.md)) |
| Chunking | Structure-aware blocks with section paths; token counts estimated from characters | Exact token counts from the bge-m3 tokenizer; tune sizes with the evaluation harness |
| OCR | Scanned PDFs and images via local Tesseract with per-page confidence and a low-confidence warning ([ADR-0013](adr/0013-ocr-and-table-extraction.md)); English data only by default | Other languages via Tesseract data (`Ocr:Languages`), deskewing; handwriting is not supported |
| Tables | Layout-based detection per page into Markdown pipe tables, kept in one chunk ([ADR-0013](adr/0013-ocr-and-table-extraction.md)) | Tables spanning page breaks are kept as separate tables; no multi-page stitching |
| Word files | `.docx` read with DocumentFormat.OpenXml; headings, lists and tables kept as Markdown ([ADR-0014](adr/0014-docx-extraction.md)) | Embedded images, footnotes, text boxes and old `.doc` files are not read |
| Encryption | Plaintext on disk and in the database | Envelope encryption for files ([ADR-0006](adr/0006-encryption-at-rest.md)) |
| API access | Local API token (`Auth:ApiToken`, `Authorization: Bearer` or `X-Api-Token`, SHA-256 + fixed-time comparison, 401 ProblemDetails, health checks open), API bound to localhost with `AllowedHosts=localhost` and CORS limited to the UI ([ADR-0017](adr/0017-api-token-and-quarantine.md)) | OIDC is not implemented; with no token configured any local process can call the API |
| Unreadable files | Password-protected or damaged PDF/Word files end `Quarantined` (terminal, reason shown, reindex refused with 409) ([ADR-0017](adr/0017-api-token-and-quarantine.md)) | Documents ingested before Phase 13 that ended `Failed` for a damaged file can still be reindexed (it fails again) |
| Very large files | `Chunking:MaxChunksPerDocument` (default 2000) caps chunks per document; a warning reports truncation (ADR-0018) | `DocumentProcessor` |
| Leaky logs | logs carry IDs and metrics only; a runtime integration test and a template scan fail the build if text, questions, prompts or tokens are logged (ADR-0018) | `LogRedactionTests`, `LogTemplateScanTests` |
| Container images | API and web Dockerfiles; built on PRs, pushed to GHCR on `v*` tags (ADR-0018) | `.github/workflows/container-image.yml` |
| Backups | `scripts/backup.sh` (encrypted pg_dump + originals) and `restore.sh`; restore covered by an integration test (ADR-0018) | [docs/backup-restore.md](backup-restore.md) |
| Prompt injection | Invisible format characters stripped at ingestion (with a warning); system prompt rule 9 marks source text as untrusted data and each source is wrapped in `<<<SOURCE n>>>` delimiters; no tools, citations verified, plain-text answers ([docs/phase-10.md](phase-10.md#prompt-injection-hardening-10c)); 3 `injection` golden-set items | An output classifier or a larger model; documents ingested before the change keep their hidden characters until re-ingested |
| Answer privacy | Restricted (Medical, Tax) passages only reach a loopback answer model; with a remote chat endpoint they are withheld with a notice and the rewriter gets no history ([ADR-0015](adr/0015-privacy-modes-and-cloud-consent.md)) | Stored earlier turns from a conversation started against a local endpoint are not re-checked if the endpoint is switched to remote mid-conversation |
| Auth | Single local user, no auth | Local accounts if the app is ever exposed beyond localhost |
| Queue durability | In-memory; restart resumes transient docs | Outbox table if several API instances are ever needed |
