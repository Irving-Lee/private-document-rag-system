# Private Document RAG System

A local-first portfolio project for building private document ingestion and future retrieval-augmented generation (RAG). The current implementation focuses on the foundation and document ingestion UI. It does not yet include AI chat, embeddings, vector search, or RAG answer generation.

## Current Phase

**Completed scope:**

- Phase 0: Foundation
- Phase 1: Backend document ingestion
- Phase 2: Frontend document ingestion UI and Phase 1 completion

## Technology Stack

- **Frontend:** Next.js, TypeScript (no complex UI library or global state management library)
- **Backend:** ASP.NET Core Web API, .NET 11, controller-based API, Swagger in `Development`
- **Database:** PostgreSQL 16 (via Docker Compose), EF Core 11, Npgsql EF Core provider
- **Storage:** Local filesystem under `storage/documents`

## Repository Structure

```text
private-document-rag-system/
  frontend/
    src/
      app/
      components/
      lib/
  backend/
    PrivateRag.slnx
    src/
      PrivateRag.Api/
      PrivateRag.Application/
      PrivateRag.Domain/
      PrivateRag.Infrastructure/
    tests/
      PrivateRag.Api.Tests/
  docs/
  scripts/
  docker-compose.yml
  README.md
```

## Local URLs and PostgreSQL Configuration

| Component | URL / Configuration |
|---|---|
| Frontend | http://localhost:3000 |
| Backend | http://localhost:5000 |
| Swagger | http://localhost:5000/swagger (Development only) |
| Backend health | http://localhost:5000/health |
| Database status | http://localhost:5000/api/system/database-status |
| PostgreSQL container port | 5432 |
| PostgreSQL host port | 5433 |

**Important:** Keep the Docker Compose port mapping as `5433:5432`. Do not revert the host port to `5432`.

**Connection string:**

```text
Host=localhost;Port=5433;Database=private_rag;Username=appuser;Password=apppassword
```

## Document Ingestion

- **Supported file types:** `.txt`, `.md`, `.pdf`
- **Maximum upload size:** 10 MB
- **Local storage:** `storage/documents` (ignored by Git)
- **Filenames:** Original filenames are stored as metadata only. Stored files use generated safe filenames.
- **PostgreSQL storage:** Document metadata and extracted text.
- **PDF extraction:** Uses PdfPig (`UglyToad.PdfPig 1.7.0-custom-5`, accepted after local restore/build verification).

**PDF limitations:**

- Only text-based PDFs are supported.
- Scanned or image-only PDFs are not supported.
- OCR is not included.

## Backend Document Endpoints

| Method | Endpoint | Description |
|---|---|---|
| POST | `/api/documents/upload` | Upload a document |
| GET | `/api/documents` | List uploaded documents |
| GET | `/api/documents/{id}` | Retrieve document metadata |
| GET | `/api/documents/{id}/content` | Retrieve extracted document text |
| DELETE | `/api/documents/{id}` | Delete a document |

## Frontend Document Ingestion UI

The frontend dashboard supports:

- Displaying backend health status and database status.
- Showing a note about future RAG features.
- Selecting and uploading supported files.
- Listing uploaded documents with their status.
- Viewing extracted text in a scrollable preview.
- Deleting uploaded documents.
- Displaying upload and error messages.

**Not included:**
- Chat functionality.
- Authentication and authorization.
- Embeddings, vector search, and RAG answer generation.

## Run Locally

### 1. Start PostgreSQL

From the repository root:

```powershell
docker compose up -d
```

### 2. Build, Run, and Test the Backend

Build the solution:

```powershell
dotnet build backend/PrivateRag.slnx
```

Run the backend:

```powershell
dotnet run --project backend/src/PrivateRag.Api/PrivateRag.Api.csproj
```

Run backend tests:

```powershell
dotnet test backend/PrivateRag.slnx
```

### 3. Configure and Run the Frontend

The frontend uses `NEXT_PUBLIC_API_BASE_URL=http://localhost:5000`, falling back to `http://localhost:5000` if the environment variable is unset.

From the repository root:

```powershell
cd frontend
npm install
npm run dev
```

Open the frontend:

http://localhost:3000

## Build, Lint, and Test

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

## 11. Manual Verification Checklist

- [ ] Backend health endpoint responds as expected.
- [ ] Database status endpoint reports the expected connectivity status.
- [ ] Dashboard displays the project name, backend health, database status, and future RAG note.
- [ ] Upload `.txt`, `.md`, and valid text-based `.pdf` files.
- [ ] View extracted document text.
- [ ] Verify chunks are automatically generated after successful text extraction.
- [ ] Retrieve chunks using `GET /api/documents/{id}/chunks`.
- [ ] Rebuild chunks using `POST /api/documents/{id}/chunks/rebuild`.
- [ ] Verify chunk inspection works in the frontend.
- [ ] Delete documents and confirm they disappear from the document list.
- [ ] Confirm deleted files are also removed from `storage/documents`.
- [ ] Verify clear error messages for unsupported file extensions.
- [ ] Verify clear error messages for empty files.

## Explicitly Excluded

The following capabilities are outside the scope of the current implementation phases.

### AI and RAG

- AI chat
- LLM calls
- Prompt orchestration
- RAG answer generation
- Embeddings
- Vector search
- Semantic search
- pgvector
- Chunking
- Citations
- Retrieval pipelines
- OCR
- MCP
- OpenAI
- Ollama
- Anthropic
- LangChain
- Semantic Kernel

### Authentication and Operations

- Authentication
- Authorization
- Audit logging
- Redis
- Kubernetes
- Deployment pipelines
- Complex microservices

### Cloud and Architecture Patterns

- Cloud storage (Azure, AWS, or GCP)
- MediatR
- CQRS

## Documentation

- `docs/phase-0.md`
- `docs/phase-1.md`
- `docs/architecture.md`
- `docs/setup.md`
