Here is a cleaned-up, better-structured version of your Markdown document with broken headings/code blocks fixed and related items grouped cleanly:

```markdown
# Phase 1 — Document Ingestion

## Scope

Phase 1 adds local document ingestion to the Private Document RAG System so users can upload private documents, persist metadata and extracted text, and expose extracted text through backend APIs. The basic frontend document ingestion UI was completed during Phase 2.

## Included Features

- **API endpoints:** Upload, list, details, extracted content, and delete
- **Validation:** Supported file types and file size limits
- **Storage:** Local file storage, PostgreSQL metadata storage, and PostgreSQL extracted text storage
- **Extraction:** Text extraction for supported document types
- **Frontend (Phase 2):** Basic document ingestion UI

## File Types & Size Limit

- **Supported extensions:** `.txt`, `.md`, `.pdf`
- **Maximum file size:** `10 MB`

## Local File Storage

- **Directory:** `storage/documents` (under the repository root)
- **Git status:** Ignored by Git and must not be committed
- **Filenames:** Original filenames are stored as metadata only; files on disk use generated safe filenames

## Database & Connection Configuration

PostgreSQL stores document metadata, processing status, extraction errors (when applicable), and extracted text.

- **Container internal port:** `5432`
- **Local host port:** `5433` (do not change back to `5432`)
- **Connection string:**

```text
Host=localhost;Port=5433;Database=private_rag;Username=appuser;Password=apppassword

```

## PDF Extraction & Limitations

* **Library:** PdfPig (`UglyToad.PdfPig 1.7.0-custom-5`, accepted after local restore/build verification)
* **Supported:** Text-based PDFs
* **Not supported:** Scanned or image-only PDFs (no OCR in Phase 1)
* **Failure handling:** PDFs with no extractable text can be marked as failed

## Backend API Endpoints

```http
POST   /api/documents/upload
GET    /api/documents
GET    /api/documents/{id}
GET    /api/documents/{id}/content
DELETE /api/documents/{id}

```

## Frontend Capabilities (Phase 2)

* Select and upload supported files (`.txt`, `.md`, `.pdf`) while displaying allowed types and the `10 MB` limit
* List uploaded documents with status, original filename, extension, file size, and uploaded date
* Fetch extracted text only when **View text** is selected
* Display extracted text in a scrollable preview area, or display failed extraction messages
* Delete uploaded documents, refresh the list after upload/delete, and clear the preview if the selected document is deleted

## Explicitly Excluded (Phases 1 & 2)

* **AI & RAG:** AI chat, LLM calls, prompt orchestration, RAG answer generation, embeddings, vector search, semantic search, pgvector, chunking, citations, retrieval pipelines, OCR, MCP, OpenAI, Ollama, Anthropic, LangChain, Semantic Kernel
* **Auth & Ops:** Authentication, authorization, audit logging, background workers, queues, Redis, Kubernetes, deployment pipelines, complex microservices
* **Cloud & Patterns:** Cloud storage (Azure, AWS, or GCP), MediatR, CQRS

## Acceptance Criteria

* [ ] `.txt`, `.md`, and real text-based `.pdf` files can be uploaded
* [ ] Extracted text can be retrieved
* [ ] Damaged or non-extractable PDFs are marked as failed
* [ ] Empty, unsupported-extension, and oversized files are rejected
* [ ] `DELETE` returns `204 No Content` and removes both database rows and the physical file
* [ ] Files are stored under `storage/documents`, and `storage/` is ignored by Git
* [ ] Metadata and extracted text are stored in PostgreSQL
* [ ] Frontend supports upload, list, preview, and delete
* [ ] No AI, LLM, RAG, embeddings, vector search, OCR, chunking, or MCP features are present

```

### Key Improvements
- **Fixed broken sections:** Several headings (`Local storage`, `Database storage`, `PDF support`, `PDF limitations`, `Backend endpoints`, `Frontend completion in Phase 2`, `Explicitly excluded`, `Acceptance criteria`) were missing `##` markers and had unclosed code blocks.
- **Grouped long exclusion list:** Split the 29 excluded items into three scannable categories (`AI & RAG`, `Auth & Ops`, `Cloud & Patterns`) while keeping every single item intact.
- **Turned acceptance criteria into a checklist:** Makes tracking completion straightforward during testing or PR reviews.

```