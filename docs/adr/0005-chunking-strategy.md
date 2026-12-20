# ADR-0005: Chunking strategy

- Status: Accepted for the ingestion phase; revisit before embeddings
- Date: 2026-12-20

## Context

Retrieval quality depends heavily on how documents are split. Vault's target documents (leases, insurance policies, contracts) have meaningful structure: headings, clauses and numbered sections. Candidate strategies: fixed-size character windows, recursive splitting on separators, and structure-aware splitting on headings/clauses.

## Decision

Ship a deterministic fixed-size character window now: `ChunkSize = 1000`, `ChunkOverlap = 200` (configurable in the `Chunking` section). The chunker never splits a UTF-16 surrogate pair, skips whitespace-only windows and records half-open offsets `[StartOffset, EndOffset)` plus the page range (`PageStart`..`PageEnd`) and the section path of the page. Text from all pages is concatenated with page markers tracked by `PageMap`, so page ranges remain accurate.

Structure-aware chunking (split on headings and clause numbers, then merge to the target size) is deferred until embeddings exist and retrieval quality can be measured against golden questions. Because offsets and page ranges are persisted, re-chunking does not need the original file layout.

## Consequences

Chunks are simple, fast to test and provider-independent, and the page metadata enables citations ("Lease §7, p. 3"). Fixed windows can cut clauses mid-sentence, which will likely need the structure-aware strategy before retrieval quality is acceptable; the `Reindex` endpoint makes re-chunking a cheap background operation.
