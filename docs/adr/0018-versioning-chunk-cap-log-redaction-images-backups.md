# ADR-0018: Remaining Vault spec gaps (versions, chunk cap, log redaction, images, backups)

Status: Accepted (Phase 14)

## Context

After Phase 13 (ADR-0017) the spec check left five gaps:

1. §11 unit test list includes **log redaction**; only a code-review comment ("document text must never reach the logs") existed.
2. §6.2 "Very large files: stream page by page; **cap per-document chunk count and report**" was not implemented.
3. §5.2 "an updated version of the same file name **creates a new version and deactivates the old chunks**" was not implemented.
4. §11 "CI/CD: build, test and evaluation on every push; **container image build on tags**": no Dockerfile or image workflow.
5. §11 "Backups: **encrypted backup** of the originals and database; **restore tested periodically**": no scripts and no test.

## Decisions

### D1. Log redaction: a runtime test plus a static guard

- **Runtime** (`LogRedactionTests`, integration): a real host with a capturing `ILoggerProvider`, a set API token, a real upload and answer. It asserts that the document text, the question, the answer and the token appear in no log line, in neither the formatted message nor the structured values. This covers what developers actually log today.
- **Static** (`LogTemplateScanTests`, API tests): every `Log*("...")` template in `backend/src` is scanned. Placeholders such as `{Text}`, `{Content}`, `{Question}`, `{Prompt}`, `{Messages}`, `{Answer}`, `{Token}`, `{Password}` are forbidden. `{Message}` is allowed, because it carries exception messages, not user text. The scan fails if fewer than 20 templates are found, so a broken regex cannot pass silently.
- No redacting logger is added. Vault's logs already contain only IDs, counts, paths and model names. A redaction filter over free-form text would give false confidence. A policy test that fails the build when someone adds `LogInformation("Chunk: {Text}")` is stronger.

**Residual risk:** ASP.NET Core or Npgsql framework logs could include a value in an unexpected place. The runtime test would catch this for the paths it exercises. If that ever happens, the fix belongs in the logging configuration (filters), not in Vault code.

### D2. Chunk cap per document

- `Chunking:MaxChunksPerDocument` (default 2000; 0 or less fails startup). The chunker runs in document order and the processor keeps the first N chunks. If the text holds at least one more chunk past N, the document gets the warning "Only the first N chunks were indexed (Chunking:MaxChunksPerDocument). Split the file or raise the limit, then reindex." A file that ends exactly at N gets no warning.
- The document still becomes `Ready`. The spec says "cap and report", not "fail". A partially indexed large file is still useful, and the warning tells the user what is missing.
- The cap is applied per run, so a reindex with a higher limit picks up the rest of the text.
- Why 2000: it is about 4–6 MB of text per document. That is far above normal household and contract documents, and it bounds memory and embedding time (embedding 2000 chunks with a 7B-model local server already takes minutes).
- Extraction already works one page at a time (text layer or OCR per page), but the extracted text of the whole document is kept in memory, and so is the full chunk list. The cap bounds what is stored and embedded, not the memory used for extraction. That is acceptable for a local single-user app; truly streaming ingestion would be a separate redesign.

### D3. New version for the same file name

- New columns on `documents`: `version int not null default 1` and `superseded_by_id uuid null` (FK to `documents.id`, `ON DELETE SET NULL`).
- Upload: after the content-hash de-duplication check, a **different** file whose name matches an existing document (case-insensitive, not already superseded) gets `version = max(version) + 1`. Every older version with that name is set to `Superseded` in the same save as the new row, with `supersededById` pointing to it.
- `Superseded` is a new terminal status. Superseded documents keep their rows, pages and chunks, but they are never searched: the raw search SQL already joins `documents` and filters `status = 'Ready'`, and the re-embed job only looks at Ready/Failed. Reindex returns 409; the file can still be viewed and deleted.
- Superseding is allowed while the old version is still ingesting. A running processor whose document became superseded fails its next status change (`MarkReady` throws), and `MarkFailed` ignores a superseded document. The old version never comes back to `Ready`.
- Re-uploading bytes identical to a stored (possibly superseded) file is still a duplicate (`200`) and does not create a new version. Identical bytes are the same document; the user can delete and re-upload to revive it.
- Deleting the current version does not reactivate the previous one. That is deliberate: the user deleted it for a reason. To go back, upload the older file again; it becomes the newest version.

### D4. Container images on tags

- `backend/src/PrivateRag.Api/Dockerfile`: multi-stage build (`dotnet/sdk:11.0` → `aspnet:11.0`), Tesseract installed for OCR, runs as the non-root `$APP_UID` user, port 8080, storage at `/app/storage` declared as a volume.
- `frontend/Dockerfile`: Next.js `output: "standalone"`, node:22-alpine, runs as `node`, port 3000. `NEXT_PUBLIC_API_BASE_URL` is a browser-side value and is therefore fixed at build time (`--build-arg`; default `http://localhost:5000`).
- `.github/workflows/container-image.yml`: on pull requests to `main` both images are **built but not pushed**, so a broken Dockerfile is caught before merge. On `main` they are built again. On a `v*` tag they are pushed to `ghcr.io/<owner>/private-rag-api` and `-web`, tagged `x.y.z`, `x.y` and `sha`. GitHub Actions cache (`type=gha`) keeps rebuilds fast.
- No `docker compose up` stack for API + web is added. Compose stays the database-only file from ADR-0002. The images are for a self-hosted deployment behind a reverse proxy (§11 "Self-hosted"). A full stack would need secrets, key mounts and backup wiring, which belongs in a deployment guide rather than in CI.

### D5. Encrypted backup and a restore test

- `scripts/backup.sh`: `pg_dump -Fc` piped straight into `openssl enc -aes-256-cbc -pbkdf2 -iter 200000`. No plaintext dump ever touches disk. The originals folder (already AES-256-GCM encrypted at rest, ADR-0006) is tarred and encrypted again so file names stay private. A `sha256` manifest is written. Files are created with `umask 077`.
- `scripts/restore.sh`: verifies the manifest, decrypts to a private temp file, runs `pg_restore --no-owner --no-privileges --exit-on-error` into the configured database, and restores the originals into an empty storage folder. A wrong passphrase or a modified file stops the restore.
- `BackupRestoreTests` (integration, every CI run): uploads a document with vectors, runs `pg_dump` inside the PostgreSQL container, restores into a fresh database with `pg_restore`, and checks that the document, chunks, embeddings and the exact vector values match. It then starts an API host against the restored database and checks that the document is `Ready`, the text is searchable, and the stored original still decrypts.
- The scripts themselves were validated by hand in the sandbox: backup, restore into a scratch database, wrong passphrase (rejected). The first run found a real bug (decrypt used a different PBKDF2 iteration count), which is why the passphrase test is part of the manual check.

## Consequences

- Migration `AddDocumentVersioning` is additive (defaults, nullable column), so existing databases upgrade in place.
- The upload path does one more small query (documents with the same name). That is acceptable for a single-user local app.
- Backups are only as safe as the passphrase storage. The docs tell users to keep the passphrase away from the backup files.
- The backup scripts need a PostgreSQL client on the host. On Windows, use WSL or Git Bash (the setup docs cover this).
