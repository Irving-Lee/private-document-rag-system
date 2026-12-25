# Local setup

## Prerequisites

| Tool | Version | Notes |
|---|---|---|
| .NET SDK | 11.0.101 | pinned by `global.json` |
| EF Core CLI | 11.0.x | `dotnet tool install --global dotnet-ef` |
| Node.js / npm | 22+ / 10+ | |
| Docker | any recent | runs PostgreSQL; also required by the integration tests unless you set `PRIVATERAG_TEST_CONNECTION` |
| Ollama | 0.5+ | optional, only for the local `bge-m3` embedding model |
| Tesseract | 5.x with English data | local OCR for scanned PDFs and images (section 4a); on by default |

## 1. PostgreSQL

```bash
cp .env.example .env          # then edit POSTGRES_PASSWORD
docker compose up -d
```

Docker Compose reads `.env` and exposes PostgreSQL on host port `5433` (container port `5432`). Host port `5433` is used because another local PostgreSQL often occupies `5432`; change `POSTGRES_PORT` in `.env` if needed and update the connection string to match.

The image is `pgvector/pgvector:pg16` (PostgreSQL 16 plus the pgvector extension). If you created the volume with an older `postgres:16` image, run `docker compose pull && docker compose up -d`; the existing data volume keeps working.

The `.env` file is git-ignored. Never commit real credentials.

## 2. Backend configuration

The API reads its connection string from user secrets (Development) or the environment. Nothing secret belongs in `appsettings*.json`.

```bash
cd backend/src/PrivateRag.Api
dotnet user-secrets set "ConnectionStrings:DefaultConnection" \
  "Host=localhost;Port=5433;Database=private_rag;Username=appuser;Password=<password from .env>"
```

For CI or containers, set the environment variable instead:

```text
ConnectionStrings__DefaultConnection=Host=...;Port=5433;Database=private_rag;Username=appuser;Password=...
```

## 2a. Encryption key (required since M4)

Original files in `storage/documents` are encrypted with AES-256-GCM. With `Encryption:Enabled=true` (the default) the backend refuses to start without a master key. Create one:

```bash
openssl rand -base64 32                          # macOS, Linux, Git Bash
[Convert]::ToBase64String((1..32 | % { Get-Random -Max 256 }))   # PowerShell
```

Store it outside the repository:

```bash
cd backend/src/PrivateRag.Api
dotnet user-secrets set "Encryption:MasterKey" "<the value>"
```

or set `Encryption__MasterKey=<value>` for containers and CI.

**Keep a copy of the key somewhere safe (a password manager).** Without it the stored files cannot be decrypted, and Vault cannot re-read a document (its text in PostgreSQL stays searchable until you reindex or delete it). If the key is lost, delete and re-upload the documents. Backups: PostgreSQL dumps contain extracted text and chunks in plaintext; keep them on an encrypted disk or in an encrypted archive, and keep the key in the same or a better-protected place than the backups.

## 2b. API token (recommended)

Vault can require a token on every API call (ADR-0017). Generate one and store it outside the repository:

```bash
openssl rand -base64 32        # macOS, Linux, WSL
```

```powershell
# Windows PowerShell: 32 random bytes as base64
[Convert]::ToBase64String((1..32 | ForEach-Object { Get-Random -Maximum 256 }))
```

```bash
cd backend/src/PrivateRag.Api
dotnet user-secrets set "Auth:ApiToken" "<the token>"
```

or set `Auth__ApiToken=<token>` for containers. Then open the Vault UI, click "API token" in the header and paste the same token once; it is kept only in that browser's local storage. Scripts send `Authorization: Bearer <token>` (or `X-Api-Token: <token>`). Health checks (`/health/live`, `/health/ready`) stay open for monitoring.

The token must be at least 16 characters. With no token set the API still only listens on localhost, and the backend logs a warning at startup. Losing the token means setting a new one in both places.

### Key rotation

1. Generate a new key.
2. Set `Encryption:MasterKey` to the new key and `Encryption:PreviousMasterKey` to the old one; restart the backend.
3. Run `POST http://localhost:5000/api/admin/encryption/rotate` (loopback only). It re-encrypts every stored file with the new key and reports `rotated`, `alreadyCurrent` and `failed`.
4. Remove `Encryption:PreviousMasterKey` and restart. `GET /api/system/encryption-status` should show 0 files with the previous key.

Files written before encryption was enabled (plaintext) are still readable; a reindex of the document encrypts them in place, or step 3 does it for all files.

## 3. Database migrations

```bash
cd backend/src/PrivateRag.Api
dotnet ef database update --project ../PrivateRag.Infrastructure --startup-project .
```

Run this after every update: M4 added `AddDocumentCloudAllowed` (`documents.cloud_allowed`), `AddQueryAudit` (`query_audit`, `query_audit_documents`) and, in Phase 7, `AddConversations` (`conversations`, `conversation_messages`); without them the related endpoints fail with `relation ... does not exist` or `column ... does not exist`.

`dotnet ef` uses a design-time factory in `PrivateRag.Infrastructure` that resolves the connection string from `ConnectionStrings__DefaultConnection` first, then from the user secret set in section 2, then defaults to `localhost:5433`. The `AddPgvectorEmbeddings` migration creates the `vector` extension. Inside the Docker image the app user is a superuser, so this works out of the box. On any other PostgreSQL the user running the migration must be allowed to create extensions, or the extension must be created once by a superuser:

```sql
CREATE EXTENSION IF NOT EXISTS vector;
```

Phase 3.1 replaced the earlier migrations with a single `InitialSchema`. If you have a database created by an earlier version, recreate it:

```bash
docker compose down -v      # deletes the postgres_data volume
docker compose up -d
dotnet ef database update --project ../PrivateRag.Infrastructure --startup-project .
```

To check that the model and migrations agree (should print "No changes"):

```bash
dotnet ef migrations has-pending-model-changes --project ../PrivateRag.Infrastructure --startup-project .
```

## 4. Run the backend

```bash
dotnet run --project backend/src/PrivateRag.Api
```

| URL | Purpose |
|---|---|
| http://localhost:5000/swagger | OpenAPI UI (Development only) |
| http://localhost:5000/health/live | Liveness: process is running |
| http://localhost:5000/health/ready | Readiness: database reachable |
| http://localhost:5000/health | JSON status (Phase 0 endpoint) |

Uploaded files are written to `storage/documents` relative to the working directory of `dotnet run` (by default `backend/src/PrivateRag.Api/storage/documents`). The folder is git-ignored.

## 4a. OCR for scanned PDFs and images

Pages of a PDF without a text layer and uploaded images (`.png`, `.jpg`, `.jpeg`) are read with the local [Tesseract](https://github.com/tesseract-ocr/tesseract) command-line tool ([ADR-0013](adr/0013-ocr-and-table-extraction.md)). Nothing leaves the machine. Install it once:

| OS | Install |
|---|---|
| Windows | The UB Mannheim build from <https://github.com/UB-Mannheim/tesseract/wiki>; tick "Add to Program PATH" during setup, or set `Ocr__ExecutablePath` to `tesseract.exe` |
| macOS | `brew install tesseract` |
| Linux (Debian/Ubuntu) | `sudo apt install tesseract-ocr` |

Check that the backend finds it:

```bash
curl -s http://localhost:5000/api/system/ocr-status
# {"enabled":true,"available":true,"version":"tesseract 5.x.y ...","languages":"eng","message":null}
```

The .NET packages bring PDF rendering (PDFium) and imaging (SkiaSharp); no other install is needed. Settings live in the `Ocr` section of `appsettings.json` (all optional): `Enabled` (true), `ExecutablePath` (`tesseract`), `Languages` (`eng`; use `eng+deu` for German data you installed), `RenderDpi` (200), `MinTextCharacters` (20; pages with less text are OCR'd), `TimeoutSecondsPerPage` (120), `MaxPages` (300 scanned pages per document), `LowConfidenceThreshold` (60 %), `TableDetectionEnabled` (true), `TableCellGapRatio` (0.025), `MaxTableColumns` (8), `MaxTableRows` (100). Environment overrides use double underscores, e.g. `Ocr__ExecutablePath=/usr/local/bin/tesseract`.

With `Ocr:Enabled=false` scanned files fail with a message that says how to enable it. Tables in text-layer PDFs are detected without OCR and are written as Markdown tables that the chunker keeps in one piece.

## 5. Embeddings (optional)

Embedding is off by default (`Embedding:Enabled = false`), so the API starts and works without Ollama. When enabled, every uploaded (or reindexed) document goes `Chunking → Embedding → Ready`; the status column shows "Embedding 12/45" while vectors are written. If the provider is down the document ends `Failed` with its chunks kept, and "Reindex" retries.

**Local model, `bge-m3` via Ollama** (default, private, ~1.2 GB download):

```bash
ollama pull bge-m3             # once; Ollama serves http://localhost:11434
curl http://localhost:11434/api/tags   # check that it is running
```

Then enable it for the API:

```bash
export Embedding__Enabled=true            # Bash/macOS/Linux
$env:Embedding__Enabled = "true"          # PowerShell
```

or set `"Embedding": { "Enabled": true }` in `appsettings.Development.json`.

**Gemini `gemini-embedding-001`** (opt-in, sends document text to Google): put the key in user secrets, never in a file:

```bash
cd backend/src/PrivateRag.Api
dotnet user-secrets set "Embedding:Provider" "gemini"
dotnet user-secrets set "Embedding:Model" "gemini-embedding-001"
dotnet user-secrets set "Embedding:ApiKey" "<your key>"
export Embedding__Enabled=true
```

| Setting | Default | Meaning |
|---|---|---|
| `Embedding:Enabled` | `false` | turn embedding on |
| `Embedding:Provider` | `ollama` | `ollama` or `gemini` |
| `Embedding:Model` | `bge-m3` | model name at the provider |
| `Embedding:Dimensions` | `1024` | must stay 1024 (pgvector column and HNSW index) |
| `Embedding:Endpoint` | `http://localhost:11434` (Ollama) / Google's API | provider base URL |
| `Embedding:BatchSize` | `32` | texts per request |
| `Embedding:MaxRetries` | `3` | retries for timeouts, 429 and 5xx |
| `Embedding:TimeoutSeconds` | `120` | per request (the first call loads the model into memory) |
| `Embedding:KeepAlive` | `10m` | Ollama: how long the model stays loaded |

Startup fails fast with a clear message when embedding is enabled but misconfigured (Gemini without `ApiKey`, unknown provider, dimensions other than 1024).

Switching models later: uploads after the switch are embedded with the new model; for the existing corpus call the bulk endpoint from the same machine:

```bash
curl -X POST http://localhost:5000/api/admin/embeddings/reindex
```

It reindexes every `Ready` or `Failed` document. Vectors of the old model are kept side by side. The endpoint only accepts loopback callers; behind a reverse proxy add authentication before exposing it.

## 6. Search

`POST /api/search` takes `{ query, top?, docTypes?, tags?, documentDateFrom?, documentDateTo? }` and returns fused results; the UI search box above the document list uses it.

```bash
curl -s http://localhost:5000/api/search -H "Content-Type: application/json" \
  -d '{"query": "can I sublet", "docTypes": ["Lease"], "top": 5}'
```

`mode` is `hybrid` when the query was embedded, otherwise `keyword` with a `notice` (embedding disabled, or Ollama not running). Search keeps working without Ollama, it just misses paraphrases.

| Setting | Default | Meaning |
|---|---|---|
| `Search:VectorCandidates` / `Search:KeywordCandidates` | `50` / `50` | chunks per ranked list before fusion |
| `Search:RrfK` | `60` | Reciprocal Rank Fusion constant |
| `Search:DefaultTop` / `Search:MaxTop` | `10` / `50` | page size |
| `Search:MaxQueryLength` | `500` | longest query |
| `Search:SnippetLength` | `300` | snippet characters |
| `Search:KeywordLanguage` | `english` | PostgreSQL text search configuration for `search_vector` |

Changing `Search:KeywordLanguage` requires recreating the generated `search_vector` column with a new migration; existing English deployments do not need it.

**After switching the embedding model** (`Embedding:Model`): the vector side only searches vectors of the configured model, so documents embedded with the old model are findable by keyword only until you reindex:

```bash
curl -X POST http://localhost:5000/api/admin/embeddings/reindex
```

Frontend:

```bash
cd frontend
npm run lint
npm run build
```

## 7. Answers (Chat)

Chat answers use a second local model, separate from the embedding model (default `qwen2.5:7b-instruct`, [ADR-0010](adr/0010-answers-with-verified-citations.md), [ADR-0011](adr/0011-follow-up-conversations.md)). Answer generation is off by default. Follow-up questions are rewritten into standalone search questions with the same model; if that fails the turn still works (the new question is searched together with the previous one). Conversations are stored only in your local PostgreSQL database (Phase 7, [docs/phase-7.md](phase-7.md)).

1. Pull the model (about 4.7 GB):

   ```bash
   ollama pull qwen2.5:7b-instruct
   ```

2. Enable it: `Chat__Enabled=true` (environment variable) or `"Chat": { "Enabled": true }` in `appsettings.Development.json`. Other settings (model, endpoint, timeout, context size) are in [docs/phase-6.md](phase-6.md#settings-chat-section).

3. Check `GET /api/system/llm-status` or ask:

   ```bash
   curl -s http://localhost:5000/api/ask -H "Content-Type: application/json" \
     -d '{"question": "What is the monthly rent?", "tags": ["lease"]}'
   ```

Hardware: 7B needs about 5–6 GB of RAM/VRAM when loaded. With a GPU Ollama uses it automatically (answers in a few seconds); on CPU the first answer also waits for the model to load (up to a minute). A smaller model (`Chat:Model=qwen2.5:3b-instruct`, `ollama pull qwen2.5:3b-instruct`) is faster but less precise. Larger model option: `ollama pull qwen2.5:14b-instruct` (9 GB) and `Chat__Model=qwen2.5:14b-instruct` (or `"Chat": { "Model": "qwen2.5:14b-instruct" }`), then restart the API and check `/api/system/llm-status`. It needs about 10–11 GB of VRAM to run fully on a GPU (answers in a few seconds); otherwise it needs about 16 GB of RAM and answers take about twice as long as 7B on CPU. On the golden set it scored the same correctness as 7B (0.955 on the answerable questions), so 7B stays the default ([docs/phase-11.md](phase-11.md)). When Ollama is stopped or the model is missing, `/api/ask` returns `503` with a clear message; search keeps working.

The live answer and conversation tests are part of `PRIVATERAG_OLLAMA_TEST=1` (below) and need this model pulled.

## 8. Run the frontend

```bash
cd frontend
npm ci
npm run dev
```

The UI uses `NEXT_PUBLIC_API_BASE_URL` (default `http://localhost:5000`) and is served at http://localhost:3000. If you change the frontend origin, add it to `Cors:AllowedOrigins` in `backend/src/PrivateRag.Api/appsettings.json`.

## 9. Tests

```bash
dotnet test backend/PrivateRag.slnx
```

| Project | What it covers | Needs |
|---|---|---|
| `PrivateRag.Application.Tests` | structure parser, chunker (overlap, surrogate pairs, whitespace), context header, page map, validator, embedding entities, embedding options | nothing |
| `PrivateRag.Api.Tests` | `/health`, `/health/live`, configuration binding, `/api/search` validation, `/api/ask` (200/400/503, SSE framing) and `llm-status` with stubs | nothing |
| `PrivateRag.Infrastructure.Tests` | adapters (request shape, batching, retries, error mapping, health checks, key never in URLs), embedding pipeline (reuse by text hash, batching, progress), Ollama chat adapter (request, NDJSON stream, pull message, retries), DI registration; hybrid extraction, table detection, Word (.docx) extraction (headings, lists, tables, broken and encrypted files), Tesseract engine with a fake process runner; the live OCR test runs only with `PRIVATERAG_OCR_TEST=1` and Tesseract installed | nothing; the live bge-m3 test runs only with `PRIVATERAG_OLLAMA_TEST=1` and a running Ollama |
| `PrivateRag.IntegrationTests` | upload → process → chunks, dedupe, reindex, validation, delete; pgvector schema and `ChunkEmbeddingStore`; embedding pipeline with a fake model (vectors stored, reuse on reindex, provider failure → `Failed`, bulk reindex, embedding disabled); hybrid search (keyword and vector hits, filters, keyword-only fallbacks, not-Ready excluded); opt-in live search test with real bge-m3; answers with citations over real hybrid search with a fake model, no-results skips the model, SSE end to end; opt-in live answer test with real qwen2.5; OCR and table ingestion (scanned PDF, image, table PDF, low-confidence warning, OCR disabled) and Word files (headings, tables, broken file) | Docker (Testcontainers `pgvector/pgvector:pg16`) |

If Docker cannot run containers (some CI sandboxes, WSL without nested Docker), point the integration tests at an existing database:

```bash
PRIVATERAG_TEST_CONNECTION="Host=localhost;Port=5432;Database=private_rag;Username=appuser;Password=..." \
  dotnet test backend/PrivateRag.slnx
```

The live tests call a real Ollama with `bge-m3` pulled. The embedding test checks that bge-m3 returns 1024-d normalised vectors and ranks a related sentence higher; the search test ingests a short lease and checks that a paraphrased question finds the subletting clause in hybrid mode and that exact amounts are found by keyword; the answer test checks that the model's answer about the rent cites the lease passage (`PRIVATERAG_CHAT_MODEL` overrides the chat model):

```bash
PRIVATERAG_OLLAMA_TEST=1 dotnet test backend/PrivateRag.slnx
```

With `PRIVATERAG_TEST_CONNECTION`, the live search test uses that database (it truncates it, like the other integration tests) and `PRIVATERAG_OLLAMA_ENDPOINT` overrides the Ollama URL (default `http://localhost:11434`).

## 10. Evaluation (optional)

The evaluation harness (Phase 8, [ADR-0012](adr/0012-rag-evaluation-harness.md)) measures retrieval, answers, refusals and follow-up rewriting over a synthetic corpus with the local models. It needs `bge-m3` (section 5), `qwen2.5:7b-instruct` for answers and the judge (section 7), Tesseract for the scanned evaluation documents (section 4a, also for `--validate-only`) and a separate, disposable database. Create it once; the user in `docker-compose.yml` is a superuser, which the runner needs to create the `vector` extension:

```bash
docker compose exec db psql -U appuser -d private_rag -c "CREATE DATABASE private_rag_eval OWNER appuser"
```

Then, from the repository root:

```bash
dotnet run --project backend/tests/PrivateRag.Evaluation -- --validate-only
dotnet run --project backend/tests/PrivateRag.Evaluation -- --retrieval-only --baseline samples/eval/baseline-retrieval.json
dotnet run --project backend/tests/PrivateRag.Evaluation -- --concurrency 1 --baseline samples/eval/baseline.json
```

The first command checks the golden set against the documents (no database or models), the second takes about a minute, the third is the full run with answers and the LLM judge (44 minutes on the 6-CPU ARM machine used for the baseline, longer with parallel answers on the same machine). Every run wipes and re-ingests the `private_rag_eval` database; never point it at your main one. Exit code 1 means a regression against the baseline, 2 an invalid golden set, 3 a database or model problem. Details, options and current numbers: [phase-8.md](phase-8.md).

## 11. Continuous integration

`.github/workflows/ci.yml` runs the `backend`, `frontend` and `evaluation` jobs on every push and pull request to `main`. All three are required status checks for merging into `main`. The `evaluation` job installs `tesseract-ocr`, pulls `bge-m3` into an `ollama/ollama` service container and runs the retrieval evaluation against `samples/eval/baseline-retrieval.json` (the `backend` job installs Tesseract for the OCR integration tests); a change that lowers Recall or MRR beyond the tolerance fails the pull request.

## 12. Troubleshooting

| Symptom | Cause and fix |
|---|---|
| `Connection refused` on start or readiness `Unhealthy` | PostgreSQL is not running: `docker compose ps`, then `docker compose up -d` |
| `relation "documents" does not exist` | Migrations not applied: run `dotnet ef database update` (section 3) |
| `type "vector" does not exist` | The pgvector extension is missing: run the migrations (section 3) on a database whose user may create extensions |
| Upload returns `413`/connection reset | File larger than the configured limit (10 MB plus form overhead) |
| Document stuck in `Uploaded` | The worker logs show the error; documents left transient are resumed on the next API start |
| `Quarantined` document | Encrypted PDF or Word file; remove the password and upload again |
| Document shows `Superseded` | A newer upload with the same file name replaced it. Upload the older file again (as a new version), or delete it |
| Warning "Only the first N chunks were indexed" | The file is larger than `Chunking:MaxChunksPerDocument`. Split it or raise the limit, then reindex |
| Backup or restore | See [docs/backup-restore.md](backup-restore.md) |
| CORS error in the browser | Frontend origin missing from `Cors:AllowedOrigins` |
| `Failed`: "OCR is not available: install Tesseract..." | Tesseract is not on `PATH`; install it (section 4a) or set `Ocr:ExecutablePath`, then reindex the document |
| `Failed`: "OCR did not finish in time" | A page took longer than `Ocr:TimeoutSecondsPerPage`; raise it or upload a smaller file, then reindex |
| Document shows a low-confidence OCR warning | The scan was poorly recognised (blurred, skewed, low resolution); answers from those pages may be wrong, so check the original. A cleaner scan (200–300 dpi) usually fixes it |
| `Failed`: "Old Word (.doc) documents are not supported" | The file is in the Word 97–2003 format; open it in Word or LibreOffice, save it as `.docx` and upload it again |
| `Failed`: "it is damaged or not a real Word document (.docx)" | The file is truncated or renamed; save it again from Word and upload it |
| Evaluation: golden-set evidence "not found" in `scanned-*` documents | Tesseract is missing, so the OCR'd evaluation documents extract empty (section 4a) |
| `ollama` connection refused / "pull the model" | Ollama is not running (`ollama serve`) or `bge-m3` is missing (`ollama pull bge-m3`) |
| Embedding request times out on first use | The model is still loading; raise `Embedding:TimeoutSeconds` or warm it up with `ollama run bge-m3 --keepalive 10m "ping"` |
| Evaluation runner: `permission denied to create extension "vector"` | The evaluation database user cannot create extensions; use the `docker-compose.yml` user or `ALTER USER appuser CREATEDB SUPERUSER;` |
| Search results say "keyword results only" | Embedding is disabled or Ollama is down; paraphrases need vectors, exact words do not |
