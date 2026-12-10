# Architecture

## Current architecture

The project currently contains a local development architecture for private
document ingestion.

```mermaid
flowchart LR
    Browser[Browser] --> Frontend[Next.js frontend<br/>localhost:3000]
    Frontend --> Api[ASP.NET Core Web API<br/>localhost:5000]
    Api --> Db[(PostgreSQL 16<br/>Docker Compose<br/>host port 5433)]
    Api --> Storage[Local file storage<br/>storage/documents]
Components
Frontend
The frontend is a Next.js TypeScript application.

Current responsibilities:

Display the project dashboard
Display backend health status
Display database status
Show a note about future RAG features
Upload supported document files
List uploaded documents
Show document ingestion status
Fetch extracted text on demand
Display extracted text in a scrollable preview area
Display upload, extraction, and API error messages
Delete uploaded documents
The frontend uses this environment variable when present:


NEXT_PUBLIC_API_BASE_URL
Default local fallback:


http://localhost:5000
The local frontend runs at:


http://localhost:3000
Backend
The backend is an ASP.NET Core Web API using controller-based endpoints.

Current responsibilities:

Health endpoint
Database connectivity endpoint
Document upload
Document validation
Document metadata persistence
Document text extraction
Document content retrieval
Document deletion
Swagger is available in Development.

The local backend runs at:


http://localhost:5000
Current system endpoints:


GET /health
GET /api/system/database-status
Current document endpoints:


POST   /api/documents/upload
GET    /api/documents
GET    /api/documents/{id}
GET    /api/documents/{id}/content
DELETE /api/documents/{id}
Database
The database is PostgreSQL 16 through Docker Compose.

The PostgreSQL container internal port is:


5432
On this machine, the PostgreSQL host port is:


5433
The backend connection string uses port 5433.

PostgreSQL stores:

document metadata
original filename metadata
generated stored filename metadata
content type
extension
file size
document processing status
extraction error messages, when applicable
extracted text
Local file storage
Uploaded files are stored under the repository root:


storage/documents
The storage/ folder is ignored by Git.

Stored filenames are generated safe filenames.

Original filenames are metadata only.

Document ingestion flow
The current ingestion flow is intentionally simple and synchronous:

The user selects a supported file in the frontend.
The frontend validates obvious client-side constraints such as file extension, empty file, and 10 MB limit.
The frontend uploads the file to the backend API.
The backend validates the upload.
The backend stores the physical file under storage/documents.
The backend stores document metadata in PostgreSQL.
The backend extracts text for supported document types.
The backend stores extracted text in PostgreSQL.
The frontend refreshes the uploaded document list.
The user can request extracted text on demand by selecting View text.
The document list does not include full extracted text. Extracted text is loaded only through the content endpoint when requested.

Supported document types
The ingestion flow supports:

.txt
.md
.pdf
Maximum upload size:


10 MB
PDF support
Text-based PDFs are supported through PdfPig.

Current local package note:


UglyToad.PdfPig 1.7.0-custom-5
This package was accepted because restore/build was verified locally.

PDF limitations
Scanned/image-only PDFs are not supported in Phase 1.

OCR is not included.

If a PDF has no extractable text, it can be marked as failed.

Current phase boundaries
Phase 0 provided:

project structure
Next.js frontend
ASP.NET Core Web API backend
PostgreSQL Docker Compose setup
health endpoint
database status endpoint
initial dashboard
initial documentation
Phase 1 added:

backend document ingestion
upload validation
local document storage
PostgreSQL metadata storage
PostgreSQL extracted text storage
text extraction for .txt, .md, and text-based .pdf
document list/content/delete endpoints
Phase 2 completed:

frontend document ingestion UI
upload from browser
document list/table
document status display
extracted text preview
delete action
frontend error messages
Phase 1 documentation completion
Current exclusions
The current architecture does not include:

AI chat
LLM calls
prompt orchestration
RAG answer generation
embeddings
vector search
semantic search
pgvector
chunking
citations
retrieval pipelines
OCR
MCP
authentication
authorization
audit logging
cloud storage
Azure, AWS, or GCP
OpenAI, Ollama, Anthropic, LangChain, or Semantic Kernel
background workers
queues
Redis
Kubernetes
deployment pipelines
complex microservices
MediatR
CQRS
Local development notes
Use the solution file:


dotnet build backend/PrivateRag.slnx
dotnet test backend/PrivateRag.slnx
Do not use backend/PrivateRag.sln.

Do not change the PostgreSQL host port back to 5432.

Docker Compose should continue mapping:


5433:5432
Uploaded documents should not be committed to Git.

The following paths should not appear in Git status:


storage/
backend/src/PrivateRag.Api/storage/