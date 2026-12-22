# Phase 5 — Hybrid search

## Scope

Phase 5 finds the right chunks for a question: meaning (pgvector cosine similarity of the query against chunk vectors) is combined with exact words (PostgreSQL full-text search), both ranked lists are fused with Reciprocal Rank Fusion, and every result carries enough context for a citation (document, page range, section path). Answers in prose and the chat UI are Phase 6. Decisions are in [ADR-0009](adr/0009-hybrid-search.md).

## Steps

| Step | Scope | Result |
|---|---|---|
| 1–2 | Decisions, ADR-0009, full-text index | Migration `AddChunkFullTextSearch`: generated `search_vector` on `document_chunks` (`english`) with a GIN index |
| 3–4 | Query embedder, search service | `IQueryEmbedder` (query purpose; never throws for provider errors), `SearchService`, `ReciprocalRankFusion`, `SnippetBuilder`, `PostgresSearchCandidateSource`, `SearchOptions` |
| 5 | API | `POST /api/search`, `GET /api/search/config`; `SearchValidationException` → `400` ProblemDetails; no query or chunk text in logs |
| 6 | Frontend | `SearchSection`: query box, type/tag/date filters, result cards (document, pages, section path, highlighted snippet, vector/keyword/both badge), full-chunk toggle, notices for keyword-only mode |
| 7 | Tests | 7 integration tests against real PostgreSQL with a fake model, 1 opt-in live test with Ollama bge-m3 |
| 8 | Documentation | This page, README, setup, architecture, ADR-0009 status |

## API

`POST /api/search` with a flat JSON body (all filters optional):

```json
{
  "query": "can the tenant sublet the flat?",
  "top": 10,
  "docTypes": ["lease"],
  "tags": ["housing"],
  "documentDateFrom": "2024-01-01",
  "documentDateTo": "2024-12-31"
}
```

The response has `mode` (`hybrid` or `keyword`), an optional `notice`, `tookMs` and `results`. Each result carries `chunkId`, `documentId`, `documentName`, `docType`, `tags`, `documentDate`, `chunkIndex`, `pageStart`, `pageEnd`, `sectionPath`, `text`, `snippet`, `matchMode` (`vector`, `keyword` or `both`), `score` (fused RRF score), `vectorRank`, `keywordRank`, `vectorDistance` and `keywordScore` (null for the side that did not match). The context header is embedding input only and is not returned.

`GET /api/search/config` reports whether semantic search is available (embedding enabled), the keyword language and the maximum `top`.

## Behaviour changes

| Before | After |
|---|---|
| No way to search | `POST /api/search` returns ranked chunks with page and section citations |
| – | Keyword-only results with `mode: "keyword"` and a notice when embedding is disabled or Ollama is down; search never returns `500` for a provider problem |
| – | Existing documents are searchable immediately after `dotnet ef database update` (the generated column indexes existing rows) |

## Migration notes

`dotnet ef database update` adds `document_chunks.search_vector` (generated, GIN-indexed). No re-embedding is needed. After switching `Embedding:Model`, reindex the corpus (`POST /api/admin/embeddings/reindex`) so the vector side uses the new model; until then, older documents stay findable by keyword.
