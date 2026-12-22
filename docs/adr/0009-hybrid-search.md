# ADR-0009: Hybrid search with Reciprocal Rank Fusion in PostgreSQL

- Status: Accepted (2026-12-21, Phase 5); implemented and merged 2026-12-22
- Date: 2026-12-21
- Relates to: [ADR-0002](0002-vector-store-pgvector.md) (pgvector), [ADR-0008](0008-structure-aware-chunking-and-embeddings.md) (embeddings)

## Context

Phase 4 leaves every chunk of a `Ready` document with a 1 024-dimension vector (`bge-m3` by default). Retrieval now has to answer questions such as "how much do I pay each month" or "can I sublet?" over leases, policies and contracts. Two failure modes matter:

- **Semantic-only search** misses exact identifiers: clause numbers ("Clause 12.3"), party names, amounts typed differently ("1,450" vs "1450").
- **Keyword-only search** misses paraphrases and synonyms ("monthly rent" vs "rent is due on the first day").

The system is single-user, runs on one machine with one PostgreSQL 16 database (ADR-0002), and must keep working when the local embedding provider is down.

## Decisions

### D1 – Keyword side: PostgreSQL full-text search

A stored, generated `search_vector tsvector` on `document_chunks`: `to_tsvector('english', coalesce(section_path, '') || ' ' || text_content)`, with a GIN index. A generated column is recomputed on every insert or update, so no triggers and no drift; existing rows are indexed by the migration itself. The section path is included so "subletting" finds "Clause 3. Subletting" even when the heading text is split across chunks.

The `english` configuration is a conscious default: stemming ("paying" → "pay"), stop words and numbers work for English documents. Multilingual documents lose some stemming, but the vector side covers them. A per-document language is out of scope.

### D2 – Fusion: Reciprocal Rank Fusion (RRF)

Each side returns its top `VectorCandidates` / `KeywordCandidates` (default 50). A chunk's fused score is `Σ 1 / (k + rank)` over the lists it appears in, with `k = 60` (the value from the original RRF paper, also the default in Elasticsearch, OpenSearch and Azure AI Search). RRF only uses ranks, so cosine distances and `ts_rank` values never need calibration; it is a few lines of code and easy to unit-test.

### D3 – Filters

`docTypes` (any-of), `tags` (any-of, PostgreSQL array overlap) and `documentDateFrom` / `documentDateTo` are applied to both candidate lists before ranking, and only chunks of `Ready` documents are considered. The vector side additionally uses only vectors of the configured `Embedding:Model`, so documents embedded with an older model stay findable by keyword until they are reindexed.

### D4 – Results

Each result returns the chunk text, document name, type, page range, section path, the match mode (`vector`, `keyword` or `both`) and the raw scores. A plain-text snippet of up to ~300 characters starts at the first keyword hit when there is one. The context header is embedding input only and is not returned (ADR-0008, D2).

### D5 – Degradation

When embedding is disabled or the provider fails, search returns keyword-only results with `mode: "keyword"` and a message. A search never fails because of the embedding provider.

### D6 – No reranker yet

A cross-encoder reranker (for example `bge-reranker-v2-m3` via Ollama) is the usual next quality step, but it adds latency and a second model to run. It is evaluated after the Phase 4 evaluation harness (M2) can measure retrieval quality; the API keeps room for it (`mode`, scores).

## Consequences

- One SQL-able design: both sides are PostgreSQL queries; no extra service to run, back up or encrypt.
- HNSW with filters is approximate: filters are applied after the index scan with an over-fetched candidate pool. On a single user's vault (thousands to tens of thousands of chunks) this is accurate enough. On pgvector 0.8+ `hnsw.iterative_scan = relaxed_order` improves recall for very selective filters; it can be enabled without changing the API.
- The generated `search_vector` costs disk (roughly the size of the chunk text) and a little insert time.
- `english` stemming is a compromise; the vector side compensates for non-English documents.
- RRF ignores how strong a match is, only its rank. With 50 candidates per side this is the standard trade-off; a weighted RRF or score normalisation is revisited together with the reranker.
