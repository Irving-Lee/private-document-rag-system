# ADR-0002: Vector store – PostgreSQL with pgvector

- Status: Accepted (2026-12-20, start of Phase 4)
- Date: 2026-12-20

## Context

The retrieval phase needs approximate nearest-neighbour search over chunk embeddings, ideally combined with lexical filters (document type, tags, date) and full-text search in one query. Options considered: the `pgvector` extension in the existing PostgreSQL database, a SQLite vector extension, and a separate Qdrant service.

## Decision

Use PostgreSQL with the `pgvector` extension. Chunk embeddings are stored in a separate `chunk_embeddings` table (one row per chunk per model, see ADR-0008) with an HNSW index for cosine distance, next to the existing `tags` GIN index and PostgreSQL full-text indexes. Docker Compose and CI use `pgvector/pgvector:pg16`.

## Consequences

One database to run, back up and encrypt; hybrid search (vector + `tsvector`) in a single SQL statement; transactions keep chunks and embeddings consistent. The trade-offs are extension installation (the Docker image must change to a pgvector-enabled image such as `pgvector/pgvector:pg16`) and weaker scaling beyond millions of vectors than a dedicated engine such as Qdrant, which is acceptable for a single-user vault. Revisit if the corpus or latency targets outgrow a single PostgreSQL instance.
