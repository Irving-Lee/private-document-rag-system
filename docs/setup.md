# Local setup

## Prerequisites

| Tool | Version | Notes |
|---|---|---|
| .NET SDK | 11.0.101 | pinned by `global.json` |
| EF Core CLI | 11.0.x | `dotnet tool install --global dotnet-ef` |
| Node.js / npm | 22+ / 10+ | |
| Docker | any recent | runs PostgreSQL; also required by the integration tests unless you set `PRIVATERAG_TEST_CONNECTION` |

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

## 3. Database migrations

```bash
cd backend/src/PrivateRag.Api
dotnet ef database update --project ../PrivateRag.Infrastructure --startup-project .
```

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

## 5. Run the frontend

```bash
cd frontend
npm ci
npm run dev
```

The UI uses `NEXT_PUBLIC_API_BASE_URL` (default `http://localhost:5000`) and is served at http://localhost:3000. If you change the frontend origin, add it to `Cors:AllowedOrigins` in `backend/src/PrivateRag.Api/appsettings.json`.

## 6. Tests

```bash
dotnet test backend/PrivateRag.slnx
```

| Project | What it covers | Needs |
|---|---|---|
| `PrivateRag.Application.Tests` | structure parser, chunker (overlap, surrogate pairs, whitespace), context header, page map, validator, embedding entities | nothing |
| `PrivateRag.Api.Tests` | `/health`, `/health/live`, configuration binding | nothing |
| `PrivateRag.IntegrationTests` | upload → process → chunks, dedupe, reindex, validation, delete; pgvector schema and `ChunkEmbeddingStore` (round trip, cosine search, constraints) | Docker (Testcontainers `pgvector/pgvector:pg16`) |

If Docker cannot run containers (some CI sandboxes, WSL without nested Docker), point the integration tests at an existing database:

```bash
PRIVATERAG_TEST_CONNECTION="Host=localhost;Port=5432;Database=private_rag;Username=appuser;Password=..." \
  dotnet test backend/PrivateRag.slnx
```

Frontend:

```bash
cd frontend
npm run lint
npm run build
```

## 7. Continuous integration

`.github/workflows/ci.yml` runs the `backend` and `frontend` jobs on every push and pull request to `main`. Both are required status checks for merging into `main`.

## 8. Troubleshooting

| Symptom | Cause and fix |
|---|---|
| `Connection refused` on start or readiness `Unhealthy` | PostgreSQL is not running: `docker compose ps`, then `docker compose up -d` |
| `relation "documents" does not exist` | Migrations not applied: run `dotnet ef database update` (section 3) |
| `type "vector" does not exist` | The pgvector extension is missing: run the migrations (section 3) on a database whose user may create extensions |
| Upload returns `413`/connection reset | File larger than the configured limit (10 MB plus form overhead) |
| Document stuck in `Uploaded` | The worker logs show the error; documents left transient are resumed on the next API start |
| `Quarantined` document | Encrypted PDF; decrypt it and upload again |
| CORS error in the browser | Frontend origin missing from `Cors:AllowedOrigins` |
