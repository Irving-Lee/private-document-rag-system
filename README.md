# Private Document RAG System

A local-first portfolio project for building private document ingestion and future retrieval-augmented generation (RAG). The current implementation supports document upload, text extraction, metadata storage, extracted text preview, document deletion, and document chunking for retrieval preparation. It does not yet include AI chat, embeddings, vector search, or RAG answer generation.


## Current Phase

Completed scope:

- Phase 0 foundation
- Phase 1 backend document ingestion
- Phase 2 frontend document ingestion UI and Phase 1 completion
- Phase 3 document chunking and retrieval preparation

## Technology Stack

- **Frontend:** Next.js, TypeScript (no complex UI library or global state management library)
- **Backend:** ASP.NET Core Web API, .NET 11, controller-based API, Swagger in `Development`
- **Database:** PostgreSQL 16 (via Docker Compose), EF Core 11, Npgsql EF Core provider
- **Storage:** Local filesystem under `storage/documents`

## 1. Repository Structure

```text
private-document-rag-system/
├── frontend/
│   └── src/
│       ├── app/
│       ├── components/
│       └── lib/
├── backend/
│   ├── PrivateRag.slnx
│   ├── src/
│   │   ├── PrivateRag.Api/
│   │   ├── PrivateRag.Application/
│   │   ├── PrivateRag.Domain/
│   │   └── PrivateRag.Infrastructure/
│   └── tests/
│       └── PrivateRag.Api.Tests/
├── docs/
├── scripts/
├── docker-compose.yml
└── README.md
```

## 2. Local URLs & PostgreSQL Configuration

| Service | URL / Configuration |
|---|---|
| Frontend | http://localhost:3000 |
| Backend | http://localhost:5000 |
| Swagger | Available in Development |
| Backend Health | http://localhost:5000/health |
| Database Status | http://localhost:5000/api/system/database-status |
| PostgreSQL Internal Port | 5432 |
| PostgreSQL Host Port | 5433 |

**Important:** Keep the Docker Compose PostgreSQL port mapping as `5433:5432`. Do not revert the host port to 5432.

### PostgreSQL Connection String

```text
Host=localhost;Port=5433;Database=private_rag;Username=appuser;Password=apppassword
```

## 3. Document Ingestion

### Supported File Types

- `.txt`
- `.md`
- `.pdf`

### Upload Configuration

| Setting | Value |
|---|---|
| Maximum upload size | 10 MB |
| Local storage | `storage/documents` |
| Git tracking | Storage directory is ignored by Git |
| Filename handling | Original filenames are stored as metadata |
| Physical filenames | Generated safe filenames |
| Metadata storage | PostgreSQL |
| Extracted text storage | PostgreSQL |

### PDF Extraction

PDF text extraction uses PdfPig:

- Package: `UglyToad.PdfPig`
- Version: `1.7.0-custom-5`
- Package accepted following local restore and build verification.
- Supports text-based PDFs only.
- Scanned or image-only PDFs are not supported.
- OCR is not included.

## 4. Backend Document Endpoints

| Method | Endpoint | Description |
|---|---|---|
| POST | `/api/documents/upload` | Upload a document |
| GET | `/api/documents` | List uploaded documents |
| GET | `/api/documents/{id}` | Get document metadata |
| GET | `/api/documents/{id}/content` | Retrieve extracted text |
| DELETE | `/api/documents/{id}` | Delete a document |

## 5. Document Chunking and Retrieval Preparation

Phase 3 introduces document chunking as a retrieval preparation step.

After a document is uploaded and its text is successfully extracted, the backend splits the extracted text into ordered chunks and stores them in PostgreSQL.

### 5.1 Chunking Configuration

The default chunking configuration is:

```text
Chunk size: 1000 characters
Chunk overlap: 200 characters
```

### 5.2 Chunking Rules

- Only successfully processed documents are chunked.
- Chunks are generated from the extracted document text.
- Each chunk is assigned a sequential `ChunkIndex`, starting from `0`.
- Each chunk stores its character count and start and end character offsets.
- Adjacent chunks overlap by `200` characters to preserve context.
- Empty or whitespace-only chunks are ignored.
- Existing chunks are deleted before rebuilding.

### 5.3 Chunk Retrieval
The backend provides an API endpoint to retrieve document chunks:

```http
GET /api/documents/{id}/chunks
```
Chunks are returned in ascending `ChunkIndex` order.

### 5.4 Chunk Rebuild
The backend provides an API endpoint to rebuild chunks:

```http
POST /api/documents/{id}/chunks/rebuild
```

The rebuild process:

- Validates that the document exists.
- Verifies that the document has been successfully processed.
- Verifies that extracted text is available.
- Deletes existing chunks.
- Generates new chunks using the configured chunking settings.
- Saves the newly generated chunks in PostgreSQL.


### 5.5 Phase 3 Scope
Phase 3 focuses on document chunking and retrieval preparation.

The following capabilities are not included:

- Embedding generation.
- Vector search.
- Semantic search.
- LLM integration.
- RAG answer generation.
- AI chat.

## 6. Frontend Document Ingestion UI

The frontend dashboard supports:

- Displaying backend health status.
- Displaying database connectivity status.
- Showing a note about future RAG capabilities.
- Selecting and uploading supported documents.
- Listing uploaded documents and their processing status.
- Viewing extracted text in a scrollable preview.
- Viewing document chunks.
- Rebuilding chunks for processed documents.
- Deleting uploaded documents.
- Displaying upload success and error messages.

**Not included:** Chat functionality, authentication, and AI features.

## 7. Run Locally

### 7.1 Start PostgreSQL

From the repository root:

```powershell
docker compose up -d
```

### 7.2 Build the Backend

```powershell
dotnet build backend/PrivateRag.slnx
```

### 7.3 Run the Backend

```powershell
dotnet run --project backend/src/PrivateRag.Api/PrivateRag.Api.csproj
```

### 7.4 Run Backend Tests

```powershell
dotnet test backend/PrivateRag.slnx
```

### 7.5 Configure and Run the Frontend

The frontend uses the following environment variable:

```text
NEXT_PUBLIC_API_BASE_URL=http://localhost:5000
```

If the variable is not configured, the frontend falls back to `http://localhost:5000`.

Run:

```powershell
cd frontend
npm install
npm run dev
```

Open the frontend:

http://localhost:3000

## 8. Build, Lint & Test

### Backend

Run from the repository root:

```powershell
dotnet build backend/PrivateRag.slnx
dotnet test backend/PrivateRag.slnx
```

### Frontend

Run from the `frontend` directory:

```powershell
npm run build
npm run lint
```

## 9. Manual Verification Checklist

- [ ] Backend health endpoint responds successfully.
- [ ] Database status endpoint reports the expected connectivity status.
- [ ] Dashboard displays project name, backend health, database status, and future RAG note.
- [ ] Upload `.txt`, `.md`, and valid text-based `.pdf` files.
- [ ] View extracted document text.
- [ ] Delete documents and verify they disappear from the document list.
- [ ] Verify deleted files are also removed from `storage/documents`.
- [ ] Verify clear error messages for unsupported extensions.
- [ ] Verify clear error messages for empty files.
- [ ] Verify chunks are automatically generated after successful text extraction.
- [ ] Retrieve chunks using `GET /api/documents/{id}/chunks`.
- [ ] Rebuild chunks using `POST /api/documents/{id}/chunks/rebuild`.
- [ ] Verify chunk inspection works in the frontend.

## 10. Explicitly Excluded Features

The current implementation focuses exclusively on document ingestion and management.

The following capabilities are intentionally excluded from the current phases.

### 10.1 AI & RAG

- AI chat and LLM integration.
- Prompt orchestration.
- RAG answer generation.
- Embeddings and vector search.
- Semantic search.
- pgvector.
- Citation generation.
- Retrieval pipelines.
- OCR.
- MCP.
- OpenAI.
- Ollama.
- Anthropic.
- LangChain.
- Semantic Kernel.

### 10.2 Authentication & Operations

- Authentication and authorization.
- Audit logging.
- Redis.
- Kubernetes.
- Deployment pipelines.
- Complex microservices.

### 10.3 Cloud & Architecture Patterns

- Cloud storage (Azure, AWS, or GCP).
- MediatR.
- CQRS.

## 11. Documentation

Additional project documentation:

- `docs/phase-0.md`
- `docs/phase-1.md`
- `docs/phase-3.md`
- `docs/architecture.md`
- `docs/setup.md`
