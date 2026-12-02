# Phase 0

## Goals

Phase 0 establishes the foundation for the Private Document RAG System.

The goal is to create a clean, scalable local development setup with:

- Next.js frontend using TypeScript
- ASP.NET Core Web API backend using .NET 11
- PostgreSQL 16 through Docker Compose
- Health check endpoint
- Backend-to-database connectivity check
- Initial documentation
- Folder structure suitable for later RAG development

## Included

Phase 0 includes:

- Frontend dashboard page
- Backend health endpoint
- Database status endpoint
- PostgreSQL Docker Compose service
- EF Core `AppDbContext`
- Npgsql provider
- Swagger in Development
- CORS policy for `http://localhost:3000`
- README and documentation files
- Basic backend test for `/health`

## Intentionally excluded

Phase 0 does not include:

- AI chat
- Prompt orchestration
- Document upload
- Document ingestion
- Document parsing
- OCR
- Chunking
- Embeddings
- Vector search
- Citations
- Retrieval pipelines
- Authentication
- Authorization
- Audit logging
- Redis
- Kubernetes
- Cloud deployment
- Complex microservices

## Acceptance criteria

Phase 0 is complete when:

1. `docker compose up -d` starts PostgreSQL successfully.
2. Backend starts at `http://localhost:5000`.
3. Swagger is available in Development.
4. `GET http://localhost:5000/health` returns a healthy response.
5. `GET http://localhost:5000/api/system/database-status` reports the database connection status.
6. Frontend starts at `http://localhost:3000`.
7. Frontend displays the backend health status.
8. Frontend displays the database status.
9. `README.md` and required documentation files exist.
10. Initial Git commit is created.

## Current local note

On this machine, PostgreSQL is mapped to host port `5433` instead of `5432`
because another local Postgres container already uses host port `5432`.

Container-internal PostgreSQL port remains `5432`.