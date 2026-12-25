# Backup and restore

Vault keeps its data in two places: the PostgreSQL database (documents, pages, chunks, vectors, conversations, audit log) and the storage folder (`DocumentStorage:BasePath`, default `backend/src/PrivateRag.Api/storage/documents`) with the stored originals. The originals are already encrypted (AES-256-GCM, ADR-0006); the database is not. Both must be backed up together, and both backup files are encrypted (ADR-0018).

## What you need

- PostgreSQL 16 client tools (`pg_dump`, `pg_restore`). On Windows, use WSL or Git Bash. The pgAdmin download includes the tools, or install "PostgreSQL 16" without the server.
- `openssl`, `tar` (present on macOS and Linux; Git Bash includes `openssl`).
- A **passphrase kept separately** from the backup files. Without it the backups cannot be restored, by design.

## Back up

Stop nothing: `pg_dump` takes a consistent snapshot while the API runs.

```bash
export VAULT_CONNECTION="Host=localhost;Port=5433;Database=private_rag;Username=appuser;Password=<db password>"
export BACKUP_PASSPHRASE="<a long passphrase, stored somewhere else>"
export STORAGE_DIR="$HOME/rag/backend/src/PrivateRag.Api/storage/documents"
bash scripts/backup.sh
```

This writes three files to `./backups` (override with `BACKUP_DIR`):

| File | Contents |
|---|---|
| `vault-<time>.dump.enc` | `pg_dump` custom format, AES-256-CBC + PBKDF2 (200 000 iterations), encrypted while streaming, no plaintext on disk |
| `vault-<time>.originals.tgz.enc` | the storage folder (encrypted at rest already, encrypted again) |
| `vault-<time>.sha256` | integrity manifest |

Copy the backups to another disk or a cloud folder of your choice. That is safe: they are encrypted. Never store the passphrase next to them.

## Restore

1. Stop the API and the web UI.
2. Restore into a **fresh, empty** database (for example a new `private_rag` after `docker compose down -v` + `docker compose up -d`). The script refuses nothing here, but `pg_restore` will fail on existing objects, which is the intended safety.
3. Run:

```bash
export VAULT_CONNECTION="Host=localhost;Port=5433;Database=private_rag;Username=appuser;Password=<db password>"
export BACKUP_PASSPHRASE="<the passphrase used for the backup>"
export STORAGE_DIR="$HOME/rag/backend/src/PrivateRag.Api/storage/documents"
bash scripts/restore.sh backups/vault-<time>.dump.enc
```

The script checks the SHA-256 manifest, decrypts into a private temp folder, runs `pg_restore --no-owner --no-privileges --exit-on-error`, and unpacks the originals into `STORAGE_DIR` (only if it is empty). A wrong passphrase or a modified file stops it with a non-zero exit code.

4. Keep the same `Encryption:MasterKey` (and the same `Encryption:PreviousKeys`, if you rotated keys). The originals and the stored embeddings can only be read with the original key. If the key is lost, restore the files but re-upload the documents. The master key belongs in the same "keep it safe" list as the passphrase.

5. Start the API and check `GET /health/ready`, then the documents list.

## Tested

`BackupRestoreTests` (integration tests, every CI run) runs `pg_dump` and `pg_restore` against real PostgreSQL 16 + pgvector, then checks that documents, chunks, vectors (byte-for-byte) and search results survive, and that the API works against the restored database.

To practise a restore without risk, restore into a scratch database and point a second API instance at it (`ConnectionStrings__DefaultConnection`).
