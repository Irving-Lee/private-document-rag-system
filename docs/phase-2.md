# Phase 2 — Frontend document ingestion UI

## Scope

Phase 2 built the browser UI for the ingestion API from Phase 1: select and upload files, see the document list with status, preview extracted text and delete documents.

## Delivered

| Capability | Detail |
|---|---|
| Upload | File picker restricted to `.txt`, `.md`, `.pdf`; allowed types and the 10 MB limit shown; client-side checks before sending |
| List | Table with file name, size, status, upload time |
| Preview | Extracted text fetched on demand (`View text`) and shown in a scrollable pane |
| Delete | Confirmation, row removed, preview cleared if it showed that document |
| Errors | Separate messages for health, upload, list and preview failures |

## Acceptance criteria

- [x] Supported files can be uploaded from the browser
- [x] Uploaded documents are listed with their processing status
- [x] Extracted text can be previewed
- [x] Documents can be deleted, including the stored file
- [x] Errors are shown per section instead of a single global banner

## Extended by Phase 3 and 3.1

Phase 3 added chunk inspection; Phase 3.1 added document metadata fields (type, tags, date), automatic polling while a document is processed, page-based preview, paged chunk loading, reindex and status badges. See [Phase 3.1](phase-3-1.md).
