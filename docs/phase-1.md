# Phase 1 — Backend document ingestion

## Scope

Phase 1 added local document ingestion: users upload private documents, the API stores the file, persists metadata and extracted text in PostgreSQL, and exposes them through the API. The basic ingestion UI was built in Phase 2.

## Delivered

| Area | Detail |
|---|---|
| Endpoints | Upload, list, details, extracted content, delete (routes listed in [architecture](architecture.md#10-api-surface); the upload route was simplified to `POST /api/documents` in Phase 3.1) |
| Validation | Extension allow-list, 10 MB limit, non-empty file |
| Storage | Local files under `storage/documents` with generated names; metadata in PostgreSQL |
| Extraction | `.txt`, `.md` and text-based `.pdf`; scanned PDFs marked `Failed` |
| Errors | Consistent JSON error responses |

## Acceptance criteria (as met in Phase 1, updated by Phase 3.1)

- [x] `.txt`, `.md` and real text-based `.pdf` files can be uploaded
- [x] Extracted text can be retrieved
- [x] Damaged or non-extractable PDFs are marked as failed
- [x] Empty, unsupported-extension and oversized files are rejected
- [x] `DELETE` returns `204 No Content` and removes both database rows and the physical file
- [x] Files are stored under `storage/documents`, which is git-ignored
- [x] Metadata and extracted text are stored in PostgreSQL

## Superseded by Phase 3.1

Phase 3.1 replaced the synchronous upload response with `202 Accepted` plus a background worker, added per-page extraction (`document_pages`), content-hash deduplication, document types/tags/dates and a typed lifecycle. See [Phase 3.1](phase-3-1.md).
