# Private Document RAG System

A local-first portfolio project for building private document ingestion and future Retrieval-Augmented Generation (RAG).

The current implementation focuses on the foundational architecture and document ingestion UI. It does not yet include AI chat, embeddings, vector search, or RAG answer generation.

## 1. Current Phase

The following phases have been completed:

- Phase 0: Project foundation and infrastructure.
- Phase 1: Backend document ingestion.
- Phase 2: Frontend document ingestion UI and Phase 1 completion.

## 2. Technology Stack

| Component | Technology |
|---|---|
| Frontend | Next.js, TypeScript |
| Backend | ASP.NET Core Web API, .NET 11 |
| API Architecture | Controller-based API |
| API Documentation | Swagger (Development environment) |
| Database | PostgreSQL 16 |
| ORM | Entity Framework Core 11 |
| Database Provider | Npgsql EF Core Provider |
| Database Hosting | Docker Compose |
| File Storage | Local filesystem (`storage/documents`) |

**Frontend design considerations:**
- No complex UI component library.
- No global state management library.

## 3. Repository Structure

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

## 4. Local URLs & PostgreSQL Configuration

### Local Service URLs

| Service | URL |
|---|---|
| Frontend | http://localhost:3000 |
| Backend | http://localhost:5000 |
| Swagger | Available in Development |
| Backend Health | http://localhost:5000/health |
| Database Status | http://localhost:5000/api/system/database-status |

### PostgreSQL Configuration

| Setting | Value |
|---|---|
| PostgreSQL Version | 16 |
| Container Internal Port | 5432 |
| Host Port | 5433 |
| Docker Compose Mapping | `5433:5432` |

**Important:** Keep the PostgreSQL Docker Compose port mapping as `5433:5432`. Do not revert the host port to 5432.

### Connection String

```text
Host=localhost;Port=5433;Database=private_rag;Username=appuser;Password=apppassword
```

## 5. Document Ingestion

### Supported File Types

- `.txt`
- `.md`
- `.pdf`

### Upload Configuration

| Setting | Configuration |
|---|---|
| Maximum Upload Size | 10 MB |
| Local Storage | `storage/documents` |
| Git Tracking | Storage directory is ignored by Git |
| Original Filename | Stored as metadata only |
| Physical Filename | Generated safe filename |
| Database Storage | Document metadata and extracted text |

### PDF Text Extraction

PDF extraction uses PdfPig.

| Setting | Value |
|---|---|
| Library | UglyToad.PdfPig |
| Version | 1.7.0-custom-5 |
| Verification | Accepted after local restore and build verification |

**Limitations:**
- Supports text-based PDFs only.
- Scanned or image-only PDFs are not supported.
- OCR is not included.

## 6. Backend Document Endpoints

| HTTP Method | Endpoint | Description |
|---|---|---|
| POST | `/api/documents/upload` | Upload a document |
| GET | `/api/documents` | Retrieve uploaded documents |
| GET | `/api/documents/{id}` | Retrieve document metadata |
| GET | `/api/documents/{id}/content` | Retrieve extracted text |
| DELETE | `/api/documents/{id}` | Delete a document |

## 7. Frontend Document Ingestion UI

The frontend dashboard supports:

- Displaying backend health status.
- Displaying database connectivity status.
- Showing a note about future RAG features.
- Selecting and uploading supported documents.
- Listing uploaded documents and their processing status.
- Viewing extracted text in a scrollable preview.
- Deleting uploaded documents.
- Displaying upload success and error messages.

**Not included:**
- Chat functionality.
- Authentication and authorization.
- AI and RAG functionality.

## 8. Run Locally

All commands below assume you are working from the repository root unless otherwise specified.

### 8.1 Start PostgreSQL

```powershell
docker compose up -d
```

### 8.2 Build the Backend

```powershell
dotnet build backend/PrivateRag.slnx
```

### 8.3 Run the Backend

```powershell
dotnet run --project backend/src/PrivateRag.Api/PrivateRag.Api.csproj
```

### 8.4 Run Backend Tests

```powershell
dotnet test backend/PrivateRag.slnx
```

### 8.5 Configure and Run the Frontend

The frontend uses the following environment variable:

```text
NEXT_PUBLIC_API_BASE_URL=http://localhost:5000
```

If the variable is not configured, the frontend falls back to:

```text
http://localhost:5000
```

Run the following commands:

```powershell
cd frontend
npm install
npm run dev
```

Open the frontend:

http://localhost:3000

## 9. Build, Lint & Test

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

## 10. Manual Verification Checklist

- [ ] Backend health endpoint responds as expected.
- [ ] Database status endpoint reports the expected connectivity status.
- [ ] Dashboard displays the project name, backend health, database status, and future RAG note.
- [ ] Upload `.txt`, `.md`, and valid text-based `.pdf` files.
- [ ] View extracted document text.
- [ ] Delete documents and confirm they disappear from the document list.
- [ ] Confirm deleted files are also removed from `storage/documents`.
- [ ] Verify clear error messages for unsupported file extensions.
- [ ] Verify clear error messages for empty files.

## 11. Explicitly Excluded Features

The current implementation focuses on document ingestion and storage. The following capabilities are intentionally excluded from the completed phases.

### 11.1 AI & RAG

- AI chat and LLM integration.
- Prompt orchestration.
- RAG answer generation.
- Embeddings and vector search.
- Semantic search.
- pgvector.
- Document chunking.
- Citation generation.
- Retrieval pipelines.
- OCR.
- MCP.
- OpenAI.
- Ollama.
- Anthropic.
- LangChain.
- Semantic Kernel.

### 11.2 Authentication & Operations

- Authentication and authorization.
- Audit logging.
- Redis.
- Kubernetes.
- Deployment pipelines.
- Complex microservices.

### 11.3 Cloud & Architecture Patterns

- Cloud storage (Azure, AWS, or GCP).
- MediatR.
- CQRS.

## 12. Documentation

Additional project documentation:

- `docs/phase-0.md`
- `docs/phase-1.md`
- `docs/architecture.md`
- `docs/setup.md`
