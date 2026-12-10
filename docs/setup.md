# Private Document RAG System

A local-first portfolio project for building private document ingestion and future retrieval-augmented generation (RAG). The current implementation focuses on the foundation and document ingestion UI, and does not yet include AI chat, embeddings, vector search, or RAG answer generation.

## Current Phase

Completed scope:

- Phase 0 foundation
- Phase 1 backend document ingestion
- Phase 2 frontend document ingestion UI and Phase 1 completion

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
Local URLs & PostgreSQL Configuration
Frontend: http://localhost:3000

Backend: http://localhost:5000 (Swagger available in Development)

Backend health: http://localhost:5000/health

Database status: http://localhost:5000/api/system/database-status

PostgreSQL container internal port: 5432

PostgreSQL host port on this machine: 5433 (keep Docker Compose mapping 5433:5432; do not revert to 5432)

Connection string:

Plaintext
Host=localhost;Port=5433;Database=private_rag;Username=appuser;Password=apppassword
Document Ingestion
Supported file types: .txt, .md, .pdf

Maximum upload size: 10 MB

Local storage: storage/documents (ignored by Git)

Filenames: Original filenames are stored as metadata only; stored files use generated safe filenames

PostgreSQL storage: Metadata and extracted text

PDF extraction: Uses PdfPig (UglyToad.PdfPig 1.7.0-custom-5, accepted after local restore/build verification). Text-based PDFs only—scanned/image-only PDFs are not supported and OCR is not included.

Backend Document Endpoints
HTTP
POST   /api/documents/upload
GET    /api/documents
GET    /api/documents/{id}
GET    /api/documents/{id}/content
DELETE /api/documents/{id}
Frontend Document Ingestion UI
The frontend dashboard supports:

Showing backend health status and database status

Showing a note about future RAG features

Selecting and uploading supported files

Listing uploaded documents with their status

Viewing extracted text in a scrollable preview

Deleting uploaded documents

Displaying upload and error messages

Chat, authentication, and AI features are not included.

Run Locally
Start PostgreSQL:

PowerShell
docker compose up -d
Build, run, and test the backend:

PowerShell
dotnet build backend/PrivateRag.slnx
dotnet run --project backend/src/PrivateRag.Api/PrivateRag.Api.csproj
dotnet test backend/PrivateRag.slnx
Configure and run the frontend (uses NEXT_PUBLIC_API_BASE_URL=http://localhost:5000, falling back to http://localhost:5000 if unset):

PowerShell
cd frontend
npm install
npm run dev
Open http://localhost:3000.

Build, Lint, and Test
From the repository root:

PowerShell
dotnet build backend/PrivateRag.slnx
dotnet test backend/PrivateRag.slnx
From the frontend folder:

PowerShell
npm run build
npm run lint
Manual Verification Checklist
[ ] Backend health and database status endpoints respond as expected

[ ] Dashboard shows project name, backend health, database status, and future RAG note

[ ] Upload .txt, .md, and real text-based .pdf files

[ ] View extracted text

[ ] Delete documents and confirm they disappear from the list and storage/documents

[ ] Verify clear error messages for unsupported extensions and empty files

Explicitly Excluded
The current phases do not include:

AI & RAG: AI chat, LLM calls, prompt orchestration, RAG answer generation, embeddings, vector search, semantic search, pgvector, chunking, citations, retrieval pipelines, OCR, MCP, OpenAI, Ollama, Anthropic, LangChain, Semantic Kernel

Auth & Ops: Authentication, authorization, audit logging, Redis, Kubernetes, deployment pipelines, complex microservices

Cloud & Patterns: Cloud storage (Azure, AWS, or GCP), MediatR, CQRS

Documentation
docs/phase-0.md

docs/phase-1.md

docs/architecture.md

docs/setup.md


### Key Fixes
- **Closed code blocks & fixed structure:** Properly closed the repository tree and HTTP endpoint blocks, and gave `Local URLs & PostgreSQL Configuration` a clear heading.
- **Split merged commands:** Separated `cd frontend`, `npm install`, and `npm run dev` (and `npm run build` / `npm run lint`) into distinct lines inside PowerShell blocks.
- **Consolidated duplicate lists:** Grouped the 27 exclusion items into scannable categories and streamlined the manual verification checklist.