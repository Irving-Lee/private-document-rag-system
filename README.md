# Private Document RAG System (Vault)

A local-first system for ingesting private documents (leases, policies, contracts, tax letters) and answering questions over them with citations. The current release covers ingestion, page-aware text extraction, structure-aware chunking, inspection, the full embedding pipeline (bge-m3 via Ollama by default, Gemini opt-in) hybrid search with filters and Chat: answers with verified citations from a local model, with saved follow-up conversations. Privacy hardening: LocalOnly mode by default (cloud models need opt-in per document), AES-256-GCM encryption of stored files, an audit log of which chunks went to which model, and complete deletion. Prompt-injection hardening: hidden Unicode characters are stripped at ingestion and source text is marked as untrusted data for the model.

## Status

| Phase | Scope | State |
|---|---|---|
| 0 | Foundation: Next.js UI, ASP.NET Core API, PostgreSQL, health checks | Done |
| 1 | Backend ingestion: upload, storage, extraction, list, delete | Done |
| 2 | Frontend ingestion UI | Done |
| 3 | Chunking and retrieval preparation | Done |
| 3.1 | Architecture hardening: lifecycle, background worker, dedupe, pages, CI, docs, ADRs | Done |
| 3.2 | Structure-aware chunking with section paths and token counts ([ADR-0008](docs/adr/0008-structure-aware-chunking-and-embeddings.md)) | Done |
| 4 | Embeddings: pgvector storage, context headers, bge-m3/Gemini adapters, `Embedding` pipeline stage with vector reuse, bulk re-embed ([ADR-0008](docs/adr/0008-structure-aware-chunking-and-embeddings.md)) | Done |
| 5 | Hybrid search: full-text index, vector + keyword candidates, Reciprocal Rank Fusion, filters, search UI, tests ([ADR-0009](docs/adr/0009-hybrid-search.md)) | Done |
| 6 | Answers with citations: local Ollama model (qwen2.5:7b-instruct), verified `[n]` citations, SSE streaming, Ask UI ([ADR-0010](docs/adr/0010-answers-with-verified-citations.md)) | Done |
| 7 | Follow-up conversations: PostgreSQL conversation store, query rewriting with fallback, history-aware prompt, Chat UI ([ADR-0011](docs/adr/0011-follow-up-conversations.md)) | Done |
| 8 | RAG evaluation harness: synthetic corpus, 73-item golden set, metrics and LLM judge, console runner, CI retrieval gate ([ADR-0012](docs/adr/0012-rag-evaluation-harness.md)) | Done |
| 9 | Real-world docs: local Tesseract for scanned PDFs and images, per-page confidence and a low-confidence warning, layout-based Markdown tables ([ADR-0013](docs/adr/0013-ocr-and-table-extraction.md)); Word `.docx` with headings, lists and tables ([ADR-0014](docs/adr/0014-docx-extraction.md)); 89-item golden set | Done |
| 10a | Privacy hardening: LocalOnly mode (default), per-document cloud consent, restricted types stay local, privacy status ([ADR-0015](docs/adr/0015-privacy-modes-and-cloud-consent.md)) | Done |
| 10b | Privacy hardening: AES-256-GCM encryption of stored files with key rotation, FR-8 query audit log, FR-7 complete deletion, storage check ([ADR-0006](docs/adr/0006-encryption-at-rest.md), [phase notes](docs/phase-10.md)) | Done |
| 10c | Prompt-injection hardening: hidden Unicode characters stripped at ingestion with a warning, system-prompt rule that source text is untrusted data, sources wrapped in delimiters, 3 `injection` golden-set items (15 documents, 92 items) ([phase notes](docs/phase-10.md#prompt-injection-hardening-10c)) | Done |
| 10d | Restricted documents (Medical, Tax) are never sent to a non-local answer model; decrypted temp files are user-only (0600) on Unix ([ADR-0015](docs/adr/0015-privacy-modes-and-cloud-consent.md), [phase notes](docs/phase-10.md#restricted-documents-and-a-remote-answer-model-10d)) | Done |
| 11 | Accuracy phase: full 92-item baseline, answer-prompt tuning (correctness 0.961, faithfulness 0.947; 370 Application tests), qwen2.5:14b documented as the accuracy option ([phase notes](docs/phase-11.md)) | Done |
| 12 | Vault spec gaps, query pipeline: evidence threshold (no model call on weak passages), confidence (`high`/`medium`/`low`/`none`), conflicting versions shown with dates (prompt rule, dated source headers; the 7B misses the conflict item), "not medical, tax or legal advice" note; 93-item golden set ([ADR-0016](docs/adr/0016-evidence-confidence-and-answer-guidance.md), [phase notes](docs/phase-12.md)) | Done |
| 13 | Vault spec gaps, security and ingestion: local API token (`Auth:ApiToken`, Bearer or `X-Api-Token`, constant-time check), `Quarantined` for password-protected and unreadable files ([ADR-0017](docs/adr/0017-api-token-and-quarantine.md), [phase notes](docs/phase-13.md)) | Done |
| 14 | Vault spec gaps, the last five: log-redaction tests (runtime and a template scan), per-document chunk cap with a warning, new version for a re-uploaded file name (`Superseded`), container images on tags, encrypted backup scripts and a pg_dump/pg_restore test ([ADR-0018](docs/adr/0018-versioning-chunk-cap-log-redaction-images-backups.md), [backup guide](docs/backup-restore.md), [phase notes](docs/phase-14.md)) | Done |

## Stack

| Concern | Choice |
|---|---|
| Frontend | Next.js 16 (App Router), React 19, TypeScript |
| Backend | ASP.NET Core Web API on .NET 11, controller-based, ProblemDetails errors |
| Database | PostgreSQL 16 with pgvector (`pgvector/pgvector:pg16`), EF Core 11, Npgsql |
| PDF | Official `PdfPig` 0.1.16 |
| Word | Official Open XML SDK `DocumentFormat.OpenXml` 3.5.1 (.docx) |
| Embeddings | `bge-m3` (1024-d) via local Ollama by default; Gemini `gemini-embedding-001` opt-in, key in user secrets |
| Storage | Local filesystem (`storage/documents`, git-ignored), files encrypted with AES-256-GCM under `Encryption:MasterKey` |
| Build settings | `Directory.Build.props` (nullable, warnings as errors), `global.json` (SDK 11.0.101) |

## Repository layout

```text
backend/
  PrivateRag.slnx
  src/PrivateRag.Api             HTTP API, exception mapping, health checks, ingestion worker
  src/PrivateRag.Application     use-case contracts, DTOs, validation, chunking, embeddings, typed errors
  src/PrivateRag.Domain          Document aggregate, pages, chunks, lifecycle rules
  src/PrivateRag.Infrastructure  EF Core, file storage, PDF/Word/text extraction, OCR, queue, processor,
                                 embedding adapters (Ollama, Gemini), chat model (Ollama), conversation store
  tests/PrivateRag.Application.Tests      structure parser, chunker, context header, page map, validator, embedding options, RRF, snippet, search validation, lifecycle, chat, conversations, the fallback, OCR and table rules, privacy policy, deletion scrubbing, hidden-text stripping, prompt delimiters, evaluation, evidence threshold, confidence and advice notes (377)
  tests/PrivateRag.Api.Tests              health endpoints, configuration binding, search, ask (with confidence and advice), conversation endpoints, the API token gate and the log-template scan (42)
  tests/PrivateRag.Infrastructure.Tests   adapters, health checks, batching, retries, embedding pipeline, query embedder, chat model, hybrid and Word extraction, OCR engine, privacy guards, file encryption, registration (107)
  tests/PrivateRag.TestSupport            fakes shared by the test projects (FakeEmbeddingModel, FakeChatModel, FakeSearchService, fakes for chat and conversations)
  tests/PrivateRag.IntegrationTests       end-to-end, pgvector storage, embedding pipeline, hybrid search, conversations, OCR, Word files, cloud consent, encryption, audit, deletion, prompt injection, temp-file permissions, remote chat endpoint filtering, quarantine, versioning, chunk cap, log redaction and backup/restore against real PostgreSQL (65)
  tests/PrivateRag.Evaluation             console runner for the golden set (not a test project)
frontend/                        Next.js UI (src/app, src/components, src/lib)
samples/eval/                    synthetic evaluation corpus, golden.json, baselines
docs/                            architecture, setup, phase notes, adr/
.github/workflows/ci.yml         backend + frontend + retrieval evaluation CI
docker-compose.yml               local PostgreSQL with pgvector
backend/src/PrivateRag.Api/Dockerfile, frontend/Dockerfile, .github/workflows/container-image.yml
scripts/backup.sh, scripts/restore.sh   encrypted backup and restore (docs/backup-restore.md)
```

## Quick start

Prerequisites: .NET SDK 11.0.101, Node.js 22+, Docker (for PostgreSQL).

```bash
cp .env.example .env          # set POSTGRES_PASSWORD
docker compose up -d          # PostgreSQL on localhost:5433

# Store the connection string outside source control
cd backend/src/PrivateRag.Api
dotnet user-secrets set "ConnectionStrings:DefaultConnection" \
  "Host=localhost;Port=5433;Database=private_rag;Username=appuser;Password=<same as .env>"
dotnet ef database update --project ../PrivateRag.Infrastructure --startup-project .
openssl rand -base64 32      # master key for stored-file encryption; keep a copy
# then: dotnet user-secrets set "Encryption:MasterKey" "<value>"  (see docs/setup.md#2a)
# and:  dotnet user-secrets set "Auth:ApiToken" "<value>"         (recommended, see docs/setup.md#2b)
dotnet run                    # http://localhost:5000, Swagger at /swagger

cd frontend
npm ci && npm run dev         # http://localhost:3000
```

Optional, for local embeddings and semantic search: install [Ollama](https://ollama.com), run `ollama pull bge-m3` and set `Embedding__Enabled=true` before `dotnet run`. Vault starts in `Privacy:Mode=LocalOnly` and refuses to start with a cloud provider or a remote endpoint; see [ADR-0015](docs/adr/0015-privacy-modes-and-cloud-consent.md). Uploaded documents are then embedded after chunking; reindexing reuses vectors of unchanged chunks. Without it, search still works on exact words (keyword-only mode). See [docs/setup.md](docs/setup.md#5-embeddings-optional).

Tests: `dotnet test backend/PrivateRag.slnx`. Retrieval quality: `dotnet run --project backend/tests/PrivateRag.Evaluation -- --retrieval-only --baseline samples/eval/baseline-retrieval.json` (needs `bge-m3` and an empty `private_rag_eval` database; see [docs/phase-8.md](docs/phase-8.md)). Integration tests start a disposable PostgreSQL container through Testcontainers; if Docker is unavailable, set `PRIVATERAG_TEST_CONNECTION` to an existing database instead. Full instructions are in [docs/setup.md](docs/setup.md).

`dotnet ef` runs through a design-time factory: it uses `ConnectionStrings__DefaultConnection` when set, otherwise the user secret above. Upgrading from a `postgres:16` volume: `docker compose pull && docker compose up -d`, then `dotnet ef database update`.

## API

| Method | Route | Result |
|---|---|---|
| `POST` | `/api/documents` | multipart `file`, `docType`, `tags`, `documentDate`, `cloudAllowed` (consent for cloud embedding) → `202` accepted, `200` if the identical file already exists, `400` validation; a different file with the same name becomes version *n+1* and the older version is set to `Superseded` (ADR-0018) |
| `GET` | `/api/documents` | list with status, type, tags, pages, chunk/embedded counts, embedding model, `cloudAllowed`, error message, `warning` (e.g. low OCR confidence, hidden characters removed) |
| `GET` | `/api/documents/config` | allowed extensions, size and name limits, document types |
| `GET` | `/api/documents/{id}` | one document (`404` if missing) |
| `GET` | `/api/documents/{id}/content` | per-page extracted text, extraction method (`Text`/`Ocr`) and OCR confidence (null for text-layer pages and Word files) |
| `GET` | `/api/documents/{id}/chunks?skip=&take=` | paged chunks with offsets, page range, section path, context header, embedded models |
| `POST` | `/api/documents/{id}/reindex` | `202` re-queued; `409` while the document is being processed |
| `DELETE` | `/api/documents/{id}` | `204`, removes rows, stored file, vectors, audit references and answer sources (complete deletion) |
| `POST` | `/api/search` | JSON `query`, `top`, `docTypes`, `tags`, `documentDateFrom`, `documentDateTo` → `{ mode, notice, tookMs, results }`; keyword-only when embedding is disabled or down; `400` invalid input |
| `GET` | `/api/search/config` | semantic availability, keyword language, max `top` |
| all | `/api/*` | require `Authorization: Bearer <token>` (or `X-Api-Token`) when `Auth:ApiToken` is set; otherwise `401` ProblemDetails. Health checks stay open (ADR-0017) |
| `POST` | `/api/ask` | JSON `question`, `top`, `docTypes`, `tags`, `documentDateFrom`, `documentDateTo` → `{ answer, found, notice, searchMode, model, tookMs, sources, processedLocally, confidence, advice }` with verified citations (`confidence`: `high`/`medium`/`low`/`none`; `advice`: null or a short "not medical, tax or legal advice" note, ADR-0016); `400` invalid input, `503` model disabled or down |
| `POST` | `/api/ask/stream` | same input, `text/event-stream` events `delta`, `done`, `error` |
| `GET` | `/api/system/llm-status` | answer model: enabled, model, endpoint, reachable |
| `POST` | `/api/conversations` | `201` new conversation; `GET /api/conversations` lists them, `GET`/`DELETE /api/conversations/{id}` load (`404` if missing) or delete (`204`) |
| `POST` | `/api/conversations/{id}/ask` | JSON `question` + filters → `{ conversationId, title, notice, question, answer, processedLocally, confidence }` (messages carry `advice`); follow-ups are rewritten for search; `400`, `404`, `409` full, `503` model down |
| `POST` | `/api/conversations/{id}/stream` | same input, `text/event-stream` events `meta` (`searchQuery`, `rewritten`, `fallback`), `delta`, `done`, `error` |
| `GET` | `/api/system/embedding-status` | enabled, provider, model, dimensions, reachable (no secrets) |
| `GET` | `/api/system/ocr-status` | OCR enabled, Tesseract available, version, languages (no paths) |
| `GET` | `/api/system/encryption-status` | files encrypted with the current or previous key, plaintext, missing (no key material) |
| `GET` | `/api/system/storage-check` | documents whose file is missing, stored files no document references |
| `GET` | `/api/audit?skip=&take=&documentId=&cloudOnly=` | newest-first query audit (FR-8): question, filters, model, `wasCloudCall`, search mode, retrieved chunk and document ids |
| `POST` | `/api/admin/encryption/rotate` | re-encrypts every stored file with `Encryption:MasterKey` (loopback only) |
| `POST` | `/api/admin/storage/orphans/delete` | deletes stored files no document references (loopback only) |
| `GET` | `/api/system/privacy-status` | privacy mode, embedding/answer models and whether their endpoints are local, cloud embedding in use, documents without vectors (no secrets) |
| `POST` | `/api/admin/embeddings/reindex` | `202` reindex all Ready/Failed documents (loopback only); `409` if embedding is disabled |
| `GET` | `/health/live`, `/health/ready` | liveness (process up) and readiness (database reachable) |

## Document lifecycle

```text
Uploaded → Extracting → Chunking → Embedding → Ready
          ↘ Failed  (retryable via reindex)
          ↘ Quarantined (password-protected or unreadable file; terminal, fix the file and upload the new copy)
          ↘ Superseded (a newer upload with the same file name; terminal, never searched)

The Embedding step is skipped when Embedding:Enabled is false (Ready then means "chunked"),
and for cloud embedding without consent or for Medical/Tax documents (ADR-0015).
```

Upload stores the file (encrypted when `Encryption:Enabled`) and a SHA-256 hash, then returns `202` immediately. A background worker (`IngestionWorker`, backed by an in-memory channel) extracts text page by page (pages without a text layer and image files go through local OCR, Word files are read with their headings, lists and tables), persists `document_pages`, chunks the combined text and marks the document `Ready`; poorly recognised OCR pages and removed hidden Unicode characters (zero-width and bidi control characters) set a warning. Interrupted documents are resumed when the API starts. The frontend polls while any document is in a transient status.

Documents with an identical content hash are not stored twice; the upload returns `200` with the existing document.

## Further documentation

- [Architecture](docs/architecture.md)
- [Local setup and troubleshooting](docs/setup.md)
- Phase notes: [Phase 1](docs/phase-1.md), [Phase 2](docs/phase-2.md), [Phase 3](docs/phase-3.md), [Phase 3.1](docs/phase-3-1.md), [Phase 4](docs/phase-4.md), [Phase 5](docs/phase-5.md), [Phase 6](docs/phase-6.md), [Phase 7](docs/phase-7.md), [Phase 8](docs/phase-8.md), [Phase 9](docs/phase-9.md), [Phase 10 (M4 privacy)](docs/phase-10.md), [Phase 11 (accuracy)](docs/phase-11.md), [Phase 12 (spec gaps)](docs/phase-12.md), [Phase 13 (spec gaps)](docs/phase-13.md), [Phase 14 (spec gaps)](docs/phase-14.md)
- Answers with citations: [ADR-0010](docs/adr/0010-answers-with-verified-citations.md)
- Follow-up conversations: [ADR-0011](docs/adr/0011-follow-up-conversations.md)
- OCR and tables: [ADR-0013](docs/adr/0013-ocr-and-table-extraction.md)
- Word files: [ADR-0014](docs/adr/0014-docx-extraction.md)
- Privacy modes and cloud consent: [ADR-0015](docs/adr/0015-privacy-modes-and-cloud-consent.md)
- Evidence threshold, confidence, conflict rule and advice note: [ADR-0016](docs/adr/0016-evidence-confidence-and-answer-guidance.md)
- API token and quarantine status: [ADR-0017](docs/adr/0017-api-token-and-quarantine.md)
- Versions, chunk cap, log redaction, images and backups: [ADR-0018](docs/adr/0018-versioning-chunk-cap-log-redaction-images-backups.md), [backup guide](docs/backup-restore.md)
- Encryption at rest, audit log and deletion: [ADR-0006](docs/adr/0006-encryption-at-rest.md)
- Evaluation harness: [ADR-0012](docs/adr/0012-rag-evaluation-harness.md)
- Architecture decision records: [modular monolith](docs/adr/0001-modular-monolith.md), [pgvector](docs/adr/0002-vector-store-pgvector.md), [local-first LLM](docs/adr/0003-local-first-llm.md), [React UI](docs/adr/0004-ui-react-nextjs.md), [fixed-window chunking (superseded)](docs/adr/0005-chunking-strategy.md), [encryption at rest](docs/adr/0006-encryption-at-rest.md), [PDF library](docs/adr/0007-pdf-library-pdfpig.md), [structure-aware chunking and embeddings](docs/adr/0008-structure-aware-chunking-and-embeddings.md), [hybrid search](docs/adr/0009-hybrid-search.md), [answers with citations](docs/adr/0010-answers-with-verified-citations.md), [follow-up conversations](docs/adr/0011-follow-up-conversations.md), [evaluation harness](docs/adr/0012-rag-evaluation-harness.md), [OCR and tables](docs/adr/0013-ocr-and-table-extraction.md), [Word files](docs/adr/0014-docx-extraction.md), [privacy modes](docs/adr/0015-privacy-modes-and-cloud-consent.md), [evidence, confidence and answer guidance](docs/adr/0016-evidence-confidence-and-answer-guidance.md), [API token and quarantine](docs/adr/0017-api-token-and-quarantine.md)
