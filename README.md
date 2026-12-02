# Private Document RAG System

A private, self-hosted foundation for a future AI-powered document ingestion,
retrieval, and question-answering platform.

This repository currently contains **Phase 0 only**.

## Phase 0 scope

Included:

- Next.js frontend with TypeScript
- ASP.NET Core Web API backend targeting `.NET 11` / `net11.0`
- C# 15 via the default language version for `net11.0`
- PostgreSQL 16 through Docker Compose
- Backend health endpoint
- Backend-to-database connectivity endpoint
- Initial project documentation
- Clean folder structure for later RAG development

Not included in Phase 0:

- AI chat or prompt orchestration
- Document upload or ingestion
- Document parsing, OCR, or chunking
- Embeddings or vector search
- Citations or retrieval pipelines
- Authentication or authorization
- Audit logging
- Redis
- Kubernetes
- Cloud deployment
- Complex microservices

## Project structure

```text
private-document-rag-system/
  frontend/
  backend/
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
  .gitignore
  README.md
