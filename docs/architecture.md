# Architecture

## 1. Current Architecture

The project currently uses a local development architecture for private document ingestion and retrieval preparation.

The architecture consists of four main components:

1. **Frontend:** Next.js TypeScript application.
2. **Backend:** ASP.NET Core Web API.
3. **Data Layer:** PostgreSQL database and local filesystem storage.

### 1.1 Architecture Diagram

```mermaid
flowchart LR
    Browser["Browser"]
    Frontend["Next.js Frontend<br/>localhost:3000"]
    Api["ASP.NET Core Web API<br/>localhost:5000"]
    Db[("PostgreSQL 16<br/>Docker Compose<br/>Host Port: 5433")]
    Storage["Local File Storage<br/>storage/documents"]

    Browser --> Frontend
    Frontend --> Api
    Api --> Db
    Api --> Storage
```

### 1.2 Component Overview

| Component | Technology | Responsibility |
|---|---|---|
| Frontend | Next.js, TypeScript | User interface, document management, extracted text preview, and chunk inspection |
| Backend | ASP.NET Core Web API | API endpoints, validation, document processing, text extraction, and chunk generation |
| Database | PostgreSQL 16 | Document metadata, extracted text, and document chunks |
| File Storage | Local filesystem | Physical document storage |
| Containerization | Docker Compose | Local PostgreSQL environment |

---

## 2. Frontend

The frontend is a Next.js application developed using TypeScript.

### 2.1 Current Responsibilities

- Display the project dashboard.
- Display backend health status.
- Display database connectivity status.
- Show a note about future RAG features.
- Upload supported document files.
- List uploaded documents.
- Display document ingestion status.
- Fetch extracted text on demand.
- Display extracted text in a scrollable preview area.
- Fetch document chunks on demand.
- Display document chunk metadata and text previews.
- Trigger chunk rebuilds for processed documents.
- Display upload, extraction, chunking, and API error messages.
- Delete uploaded documents.

### 2.2 API Configuration

The frontend uses the following environment variable:

```text
NEXT_PUBLIC_API_BASE_URL
```

Default local fallback:

```text
http://localhost:5000
```

Local frontend URL:

```text
http://localhost:3000
```

---

## 3. Backend

The backend is an ASP.NET Core Web API using controller-based endpoints.

### 3.1 Current Responsibilities

- Health monitoring endpoint.
- Database connectivity endpoint.
- Document upload.
- Document validation.
- Document metadata persistence.
- Document text extraction.
- Document content retrieval.
- Document chunk generation.
- Document chunk inspection.
- Document chunk rebuild.
- Document deletion.

Swagger is available in the Development environment.

Local backend URL:

```text
http://localhost:5000
```

### 3.2 System Endpoints

| Method | Endpoint | Purpose |
|---|---|---|
| GET | `/health` | Backend health check |
| GET | `/api/system/database-status` | Database connectivity status |

### 3.3 Document Endpoints

| Method | Endpoint | Purpose |
|---|---|---|
| POST | `/api/documents/upload` | Upload a document |
| GET | `/api/documents` | List uploaded documents |
| GET | `/api/documents/{id}` | Retrieve document metadata |
| GET | `/api/documents/{id}/content` | Retrieve extracted text |
| DELETE | `/api/documents/{id}` | Delete a document |

### 3.4 Document Chunk Endpoints

| Method | Endpoint | Purpose |
|---|---|---|
| GET | `/api/documents/{id}/chunks` | Retrieve ordered chunks for a document |
| POST | `/api/documents/{id}/chunks/rebuild` | Rebuild chunks for a processed document |

---

## 4. Database

The database is PostgreSQL 16 hosted through Docker Compose.

### 4.1 PostgreSQL Configuration

Container internal port:

```text
5432
```

Local machine host port:

```text
5433
```

Docker Compose port mapping:

```text
5433:5432
```

The backend connection string uses host port `5433`.

**Important:** Do not change the PostgreSQL host port back to `5432`.

### 4.2 Stored Data

PostgreSQL stores:

- Document metadata.
- Original filename metadata.
- Generated stored filename metadata.
- Content type.
- File extension.
- File size.
- Document processing status.
- Extraction error messages, when applicable.
- Extracted document text.
- Document chunk text.
- Document chunk metadata.

### 4.3 Document Chunk Storage

Phase 3 adds document chunk storage.

Document chunks are stored in PostgreSQL and associated with their source document.

Each chunk stores:

- Chunk ID.
- Document ID.
- Chunk index.
- Chunk text content.
- Character count.
- Start character index.
- End character index.
- Creation timestamp.

Recommended database constraints:

- Index on `DocumentId`.
- Unique index on `(DocumentId, ChunkIndex)`.

This allows chunks to be retrieved in source-document order and prepares the system for future embedding and retrieval phases.

---

## 5. Local File Storage

Uploaded physical documents are stored under the repository root:

```text
storage/documents
```

### 5.1 Storage Rules

- The `storage/` directory is ignored by Git.
- Physical filenames are generated safe filenames.
- Original filenames are stored as metadata only.
- Uploaded documents are not committed to source control.

The following paths should not appear in Git status:

```text
storage/
backend/src/PrivateRag.Api/storage/
```

---

## 6. Document Ingestion and Chunking Flow

The current document ingestion flow is intentionally simple and synchronous.

### 6.1 Ingestion Workflow

```mermaid
flowchart TD
    A["User selects document"]
    B["Frontend validates file"]
    C["Upload to Backend API"]
    D["Backend validates upload"]
    E["Store physical file"]
    F["Persist metadata in PostgreSQL"]
    G["Extract document text"]
    H["Persist extracted text"]
    I["Generate document chunks"]
    J["Persist chunks in PostgreSQL"]
    K["Return upload result"]
    L["Refresh document list"]

    A --> B
    B --> C
    C --> D
    D --> E
    E --> F
    F --> G
    G --> H
    H --> I
    I --> J
    J --> K
    K --> L
```

### 6.2 Processing Steps

1. The user selects a supported file in the frontend.
2. The frontend validates obvious client-side constraints:
   - File extension.
   - Empty file.
   - Maximum 10 MB upload size.
3. The frontend uploads the file to the backend API.
4. The backend validates the upload.
5. The backend stores the physical file under `storage/documents`.
6. The backend stores document metadata in PostgreSQL.
7. The backend extracts text for supported document types.
8. The backend stores extracted text in PostgreSQL.
9. The backend generates chunks from the extracted text.
10. The backend stores document chunks in PostgreSQL.
11. The backend returns the upload result.
12. The frontend refreshes the uploaded document list.

### 6.3 Extracted Text Retrieval

The document list does not include the full extracted text.

Extracted text is retrieved on demand through:

```http
GET /api/documents/{id}/content
```

When the user selects **View Text**, the frontend requests the content endpoint and displays the extracted text in a scrollable preview area.

This avoids transferring the full extracted document content when retrieving the document list.

### 6.4 Chunk Retrieval

Document chunks are retrieved on demand through:

```http
GET /api/documents/{id}/chunks
```

When the user selects **View Chunks**, the frontend requests the chunk endpoint and displays:

- Chunk index.
- Character range.
- Character count.
- Chunk text preview.

This keeps the document list lightweight while still allowing chunk inspection.

### 6.5 Chunk Rebuild

Chunks can be rebuilt for a processed document through:

```http
POST /api/documents/{id}/chunks/rebuild
```

The rebuild flow:

1. Validates that the document exists.
2. Validates that the document has `Processed` status.
3. Validates that extracted text exists.
4. Deletes existing chunks for the document.
5. Generates replacement chunks.
6. Saves the new chunks in PostgreSQL.
7. Returns a rebuild summary.

The rebuild response includes:

- Document ID.
- Chunk count.
- Chunk size.
- Chunk overlap.

---

## 7. Document Chunking Strategy

Phase 3 uses a fixed-size character-based chunking strategy with overlap.

### 7.1 Default Chunking Settings

```text
Chunk size: 1000 characters
Chunk overlap: 200 characters
```

### 7.2 Chunking Rules

- Only documents with `Processed` status are chunked.
- Only documents with extracted text are chunked.
- Existing chunks are deleted before rebuilding.
- Chunks are stored in source order using `ChunkIndex`.
- Character offsets are stored for each chunk.
- Empty or whitespace-only chunks are ignored.

### 7.3 Example

For a document with extracted text longer than 2000 characters:

```text
Chunk 0: characters 0-999
Chunk 1: characters 800-1799
Chunk 2: characters 1600-2599
```

The overlap preserves some surrounding context between adjacent chunks and prepares the project for later semantic retrieval.

### 7.4 Why Character-Based Chunking

Character-based chunking is used in Phase 3 because it is:

- Simple.
- Deterministic.
- Easy to test.
- Independent of any AI or tokenization provider.
- Suitable as a first retrieval-preparation step.

Token-aware, heading-aware, semantic, or recursive chunking strategies are intentionally deferred to later phases.

---

## 8. Supported Document Types

The current ingestion flow supports:

| Extension | Supported | Extraction Method |
|---|---|---|
| `.txt` | Yes | Text reading |
| `.md` | Yes | Text reading |
| `.pdf` | Yes | PdfPig |

Maximum upload size:

```text
10 MB
```

### 8.1 PDF Support

Text-based PDFs are supported through PdfPig.

Current local package:

```text
UglyToad.PdfPig 1.7.0-custom-5
```

This package was accepted following local restore and build verification.

### 8.2 PDF Limitations

- Scanned or image-only PDFs are not supported in the current implementation.
- OCR is not included.
- PDFs without extractable text can be marked as failed.

---

## 9. Current Phase Boundaries

### 9.1 Phase 0 – Project Foundation

Phase 0 provided:

- Project structure.
- Next.js frontend.
- ASP.NET Core Web API backend.
- PostgreSQL Docker Compose setup.
- Backend health endpoint.
- Database status endpoint.
- Initial dashboard.
- Initial documentation.

### 9.2 Phase 1 – Backend Document Ingestion

Phase 1 added:

- Backend document ingestion.
- Upload validation.
- Local document storage.
- PostgreSQL metadata storage.
- PostgreSQL extracted text storage.
- Text extraction for `.txt`, `.md`, and text-based `.pdf`.
- Document list endpoint.
- Document content endpoint.
- Document deletion endpoint.

### 9.3 Phase 2 – Frontend Document Ingestion UI

Phase 2 completed:

- Frontend document ingestion UI.
- Document uploads from browser.
- Document list and table.
- Document status display.
- Extracted text preview.
- Document deletion action.
- Frontend error messages.
- Phase 1 documentation completion.

### 9.4 Phase 3 – Document Chunking and Retrieval Preparation

Phase 3 adds:

- `DocumentChunk` domain entity.
- PostgreSQL chunk storage.
- Fixed-size character chunking with overlap.
- Automatic chunk generation after successful text extraction.
- Chunk inspection API endpoint.
- Chunk rebuild API endpoint.
- Frontend chunk viewing.
- Frontend chunk rebuild action.
- Documentation for chunking and retrieval preparation.

Phase 3 prepares the system for future embedding and retrieval work but does not add embeddings, vector search, or chat.

---

## 10. Current Architecture Exclusions

The current architecture intentionally excludes the following capabilities.

### 10.1 AI & RAG

- AI chat.
- LLM calls.
- Prompt orchestration.
- RAG answer generation.
- Embeddings.
- Vector search.
- Semantic search.
- pgvector.
- Citations.
- Retrieval pipelines beyond chunk inspection and rebuild.
- OCR.
- OpenAI.
- Ollama.
- Anthropic.
- LangChain.
- Semantic Kernel.
- MCP.

### 10.2 Authentication & Security Operations

- Authentication.
- Authorization.
- Audit logging.

### 10.3 Infrastructure & Deployment

- Cloud storage.
- Azure, AWS, or GCP.
- Background workers.
- Message queues.
- Redis.
- Kubernetes.
- Deployment pipelines.
- Complex microservices.

### 10.4 Architecture Patterns

- MediatR.
- CQRS.

---

## 11. Local Development Notes

### 11.1 Solution File

Always use the following solution file:

```powershell
dotnet build backend/PrivateRag.slnx
dotnet test backend/PrivateRag.slnx
```

**Do not use:**

```text
backend/PrivateRag.sln
```

### 11.2 PostgreSQL Port Configuration

Do not change the PostgreSQL host port back to `5432`.

Docker Compose must continue using:

```text
5433:5432
```

The backend connection string must continue using host port `5433`.

### 11.3 Document Storage

Uploaded documents must not be committed to Git.

Ensure the following paths remain excluded:

```text
storage/
backend/src/PrivateRag.Api/storage/
```

---

## 12. Architecture Evolution

The current architecture provides the foundation for future RAG capabilities.

Completed or current capabilities include:

- Document ingestion.
- Text extraction.
- Extracted text storage.
- Document chunking.
- Chunk inspection.
- Chunk rebuild.

Future architectural enhancements may include:

- Embedding generation for chunks.
- PostgreSQL pgvector integration.
- Semantic similarity search.
- Retrieval pipelines.
- Context-aware LLM responses.
- Source citations.
- AI chat interface.

These future capabilities are not part of Phase 3 and should be introduced in subsequent development phases.
