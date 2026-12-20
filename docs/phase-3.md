# Phase 3 — Chunking and retrieval preparation

## Scope

Phase 3 splits extracted text into ordered, overlapping chunks stored in PostgreSQL so later phases can embed and retrieve them.

## Delivered (as amended by Phase 3.1)

| Item | Detail |
|---|---|
| Entity | `DocumentChunk` (index, text, character count, half-open offsets, page range) |
| Table | `document_chunks`, unique `(document_id, chunk_index)`, FK cascade delete |
| Strategy | Fixed-size character windows, 1000 characters with 200 overlap ([ADR-0005](adr/0005-chunking-strategy.md)) |
| Trigger | Generated automatically by the ingestion worker after successful extraction |
| Inspection | `GET /api/documents/{id}/chunks?skip=&take=` returns a page of chunks plus the total |
| Re-chunking | `POST /api/documents/{id}/reindex` re-runs extraction and chunking in the background |

Phase 3 originally exposed `POST /api/documents/{id}/chunks/rebuild` and returned all chunks in one response. Phase 3.1 replaced both with the paged endpoint and the generic reindex endpoint.

## Chunking rules

1. Only text from successfully extracted pages is chunked.
2. Existing pages and chunks for the document are deleted before a (re)build.
3. Chunks are numbered from 0 in source order.
4. Overlap of 200 characters preserves context across boundaries.
5. Whitespace-only windows are skipped.
6. Windows never split a surrogate pair.

Example for continuous text longer than 2600 characters:

```text
Chunk 0: characters 0–1000
Chunk 1: characters 800–1800
Chunk 2: characters 1600–2600
```

## Acceptance criteria

- [x] Chunks are generated automatically after extraction
- [x] Chunk indexes are sequential and offsets correct
- [x] Overlap equals the configured value
- [x] Reindexing replaces chunks instead of duplicating them
- [x] Chunks are viewable in the UI
- [x] Documents without extractable text are not chunked and end as `Failed`
