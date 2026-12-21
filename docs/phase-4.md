# Phase 4 — Embeddings

## Scope

Phase 4 makes every chunk a vector ready for retrieval: structure-aware chunking with a context header, pgvector storage, local (bge-m3 via Ollama) and opt-in cloud (Gemini) embedding adapters, and an `Embedding` stage in the ingestion pipeline. No search endpoints yet; they are Phase 5. Decisions are in [ADR-0008](adr/0008-structure-aware-chunking-and-embeddings.md), [ADR-0002](adr/0002-vector-store-pgvector.md) and [ADR-0003](adr/0003-local-first-llm.md).

## Steps

| Step | Scope | Result |
|---|---|---|
| 1–2 | Decisions, ADRs, structure-aware chunker, context header | `StructureParser`, `TextChunker` v2, `ContextHeaderBuilder`; `section_path`, `token_count`, `context_header` on chunks |
| 3 | Database and pgvector | Image `pgvector/pgvector:pg16`; migration `AddPgvectorEmbeddings` (`vector` extension, `embedding_models`, `chunk_embeddings vector(1024)` with HNSW cosine index, `embedded_text_hash`); raw-SQL `ChunkEmbeddingStore` |
| 4 | Abstractions and adapters | `IEmbeddingModel` (+ `EmbeddingPurpose`), `HttpEmbeddingModel` (batching, retries, validation), `OllamaEmbeddingModel`, `GeminiEmbeddingModel` (key in header only), `EmbeddingOptions` with fail-fast validation, `FakeEmbeddingModel` |
| 5 | Pipeline, API, UI | `Chunking → Embedding → Ready`; vector reuse by text hash; progress counts; `Failed` with chunks kept when the provider is down; `embedding-status` and loopback-only bulk reindex endpoints; UI progress, chunk header/badge, embeddings card |

## Behaviour changes

| Before | After |
|---|---|
| `Ready` meant "chunked" | `Ready` means "chunked, and embedded when `Embedding:Enabled` is true" |
| Chunks were fixed 1000-character windows | Structure-aware chunks with `Title › Section path` headers |
| No vectors | One `chunk_embeddings` row per chunk per model, 1024 dimensions |
| Reindex always redid everything | Unchanged chunks (same embedded text hash and model) reuse their vector |
| Embedding status reserved | `GET /api/system/embedding-status` reports configuration and provider reachability |

## Migration notes

Existing databases: `dotnet ef database update` adds `chunk_count`, `embedded_chunk_count` and `embedding_model_id` to `documents`. Documents ingested before this phase have no counts until reindexed.
