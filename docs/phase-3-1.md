# Phase 3.1 — Architecture hardening

## Scope

Phase 3.1 implements the eight work items from the December 2026 code review. No retrieval or AI features were added; the goal was to make ingestion correct, testable and safe to build on.

## Work items

| # | Item | What changed |
|---|---|---|
| 1 | CI and branch protection | `.github/workflows/ci.yml` with `backend` (build + test, Testcontainers) and `frontend` (lint + build) jobs; both required for `main` |
| 2 | Secrets and PDF library | Connection string moved to user secrets/environment variables; Compose credentials from git-ignored `.env`; `UglyToad.PdfPig 1.7.0-custom-5` replaced by official `PdfPig 0.1.16` ([ADR-0007](adr/0007-pdf-library-pdfpig.md)) |
| 3 | Pure, tested chunker | `TextChunker` in Application with `ITextChunker`; `ChunkingOptions` bound from configuration; table-driven tests for short text, exact multiples, whitespace-only windows, surrogate pairs at every boundary and overlap arithmetic. Fixes the 500 on emoji at a chunk boundary |
| 4 | Typed errors | `DocumentValidationException`, `DocumentNotFoundException`, `DocumentConflictException` mapped to ProblemDetails by `GlobalExceptionHandler`; `Failed`/`Quarantined` states with messages replace string matching. Fixes the 500 on long file names |
| 5 | Build standards | `Directory.Build.props` (net11.0, nullable, warnings as errors), `global.json` (SDK 11.0.101), `.editorconfig` (UTF-8, LF); ADRs [0001](adr/0001-modular-monolith.md)–[0007](adr/0007-pdf-library-pdfpig.md) |
| 6 | Schema groundwork for embeddings | `DocumentPage` (per-page text and extraction method), `content_hash` with dedupe, `doc_type`, `tags text[]` with GIN index, `document_date`, chunk `page_start`/`page_end`, `Quarantined` status, snake_case naming, single `InitialSchema` migration |
| 7 | Asynchronous ingestion | `DocumentProcessor` behind `IIngestionQueue` (in-memory channel) and `IngestionWorker` (`BackgroundService`); transient documents resumed on startup |
| 8 | API and UI alignment | `POST /api/documents`, `GET /api/documents/config`, `POST /{id}/reindex`, `GET /{id}/chunks?skip=&take=`, `/health/live` + `/health/ready`; frontend: single API client with ProblemDetails parsing, mojibake removed, status polling, metadata form, page preview, status badges; `phase-1.md` and `setup.md` rewritten |

## Behaviour changes

| Before | After |
|---|---|
| Upload processed synchronously and returned the finished document | Upload returns `202 Accepted`; a worker processes the document |
| Re-uploading a file created a duplicate | Identical content returns `200` with the existing document |
| `POST /api/documents/upload` | `POST /api/documents` |
| `POST /{id}/chunks/rebuild` | `POST /{id}/reindex` (also re-extracts) |
| `GET /{id}/chunks` returned everything | Paged with `skip`/`take` and `total` |
| `Processed` / `Processing` statuses | `Uploaded → Extracting → Chunking → Ready`, plus `Failed` and `Quarantined` |
| Extracted text in one `document_content` row | One `document_pages` row per page |

The schema change is breaking for existing data: drop and recreate the database (`docker compose down -v`, then `dotnet ef database update`).

## Bugs fixed during validation

| Bug | Fix |
|---|---|
| Chunks and pages inserted through navigations were tracked as `Modified`, causing concurrency errors | Explicitly added entities to the context after loading the document |
| Startup resume query used `IsTransient`, which EF cannot translate | Materialize candidate rows and filter in memory |
| Duplicate JSON key in `appsettings.Development.json` crashed startup | Removed |
| The .NET configuration binder appends to pre-populated collections, duplicating `AllowedExtensions` | Normalising setter with de-duplication, regression test |

## Verification

| Check | Result |
|---|---|
| `dotnet build` (Release, warnings as errors) | 0 warnings, 0 errors |
| `dotnet test` | 40 passing (27 Application, 5 Api, 8 Integration) |
| `npm run lint`, `npm run build` | clean |
| Live E2E against PostgreSQL | upload (txt, md, PDF, emoji file name), 11 MB and 300-character name rejected with `400`, duplicate `200`, 3-page PDF page ranges, 409 while processing, reindex of failed document, delete removes rows and file |
| `dotnet ef migrations has-pending-model-changes` | no pending changes |
