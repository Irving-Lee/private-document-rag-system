# Architecture

## 1. Current Architecture

The project currently uses a local development architecture for private document ingestion.

The architecture consists of three main components:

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
| Frontend | Next.js, TypeScript | User interface and document management |
| Backend | ASP.NET Core Web API | API endpoints, validation, and document processing |
| Database | PostgreSQL 16 | Document metadata and extracted text |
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
- Display upload, extraction, and API error messages.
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

## 6. Document Ingestion Flow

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
    I["Return upload result"]
    J["Refresh document list"]

    A --> B
    B --> C
    C --> D
    D --> E
    E --> F
    F --> G
    G --> H
    H --> I
    I --> J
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
9. The backend returns the upload result.
10. The frontend refreshes the uploaded document list.

### 6.3 Extracted Text Retrieval

The document list does not include the full extracted text.

Extracted text is retrieved on demand through:

```http
GET /api/documents/{id}/content
```

When the user selects **View Text**, the frontend requests the content endpoint and displays the extracted text in a scrollable preview area.

This avoids transferring the full extracted document content when retrieving the document list.

---

## 7. Supported Document Types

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

### 7.1 PDF Support

Text-based PDFs are supported through PdfPig.

Current local package:

```text
UglyToad.PdfPig 1.7.0-custom-5
```

This package was accepted following local restore and build verification.

### 7.2 PDF Limitations

- Scanned or image-only PDFs are not supported in the current implementation.
- OCR is not included.
- PDFs without extractable text can be marked as failed.

---

## 8. Current Phase Boundaries

### 8.1 Phase 0 – Project Foundation

Phase 0 provided:

- Project structure.
- Next.js frontend.
- ASP.NET Core Web API backend.
- PostgreSQL Docker Compose setup.
- Backend health endpoint.
- Database status endpoint.
- Initial dashboard.
- Initial documentation.

### 8.2 Phase 1 – Backend Document Ingestion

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

### 8.3 Phase 2 – Frontend Document Ingestion UI

Phase 2 completed:

- Frontend document ingestion UI.
- Document uploads from browser.
- Document list and table.
- Document status display.
- Extracted text preview.
- Document deletion action.
- Frontend error messages.
- Phase 1 documentation completion.

---

## 9. Current Architecture Exclusions

The current architecture intentionally excludes the following capabilities.

### 9.1 AI & RAG

- AI chat.
- LLM calls.
- Prompt orchestration.
- RAG answer generation.
- Embeddings.
- Vector search.
- Semantic search.
- pgvector.
- Document chunking.
- Citations.
- Retrieval pipelines.
- OCR.
- OpenAI.
- Ollama.
- Anthropic.
- LangChain.
- Semantic Kernel.
- MCP.

### 9.2 Authentication & Security Operations

- Authentication.
- Authorization.
- Audit logging.

### 9.3 Infrastructure & Deployment

- Cloud storage.
- Azure, AWS, or GCP.
- Background workers.
- Message queues.
- Redis.
- Kubernetes.
- Deployment pipelines.
- Complex microservices.

### 9.4 Architecture Patterns

- MediatR.
- CQRS.

---

## 10. Local Development Notes

### 10.1 Solution File

Always use the following solution file:

```powershell
dotnet build backend/PrivateRag.slnx
dotnet test backend/PrivateRag.slnx
```

**Do not use:**

```text
backend/PrivateRag.sln
```

### 10.2 PostgreSQL Port Configuration

Do not change the PostgreSQL host port back to `5432`.

Docker Compose must continue using:

```text
5433:5432
```

### 10.3 Document Storage

Uploaded documents must not be committed to Git.

Ensure the following paths remain excluded:

```text
storage/
backend/src/PrivateRag.Api/storage/
```

---

## 11. Architecture Evolution

The current architecture provides the foundation for future RAG capabilities.

Future architectural enhancements may include:

- Document chunking and preprocessing.
- Embedding generation.
- PostgreSQL pgvector integration.
- Semantic similarity search.
- Retrieval pipelines.
- Context-aware LLM responses.
- Source citations.
- AI chat interface.

These capabilities are not part of the current implementation and should be introduced in subsequent development phases.