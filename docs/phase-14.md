# Phase 14: the last five Vault spec gaps

Phase 12 and 13 closed seven of the eleven gaps found when the Vault spec was checked requirement by requirement. This phase closes the remaining five in one branch, `phase-14/remaining-gaps`. The design decisions are in [ADR-0018](adr/0018-versioning-chunk-cap-log-redaction-images-backups.md).

| Gap (spec) | What was built | Tests |
|---|---|---|
| Log redaction (§11 "Leaky logs") | Runtime test with a capturing logger over a real upload and answer; static scan of every `Log*` template | `LogRedactionTests` (integration), `LogTemplateScanTests` (API) |
| Chunk cap for very large files (§6.2) | `Chunking:MaxChunksPerDocument` (default 2000), document warning when truncated | `DocumentVersioningTests` (cap validation), `VersioningAndCapTests` (integration: capped, and exactly-at-cap is not truncated) |
| New version for the same file name (§5.2) | `version`, `superseded_by_id`, `Superseded` terminal status, frontend badge and note | `DocumentVersioningTests` (domain), `VersioningAndCapTests` (integration) |
| Container image on tags (§11) | API and web Dockerfiles, `container-image.yml` (build on PRs, push to GHCR on `v*`) | Built and run locally (see below); CI builds on this PR |
| Encrypted backups, restore tested (§11) | `scripts/backup.sh`, `scripts/restore.sh`, [backup guide](backup-restore.md) | `BackupRestoreTests` (pg_dump → pg_restore → API on the restored copy); scripts run by hand |

## Validation

`scripts/validate.sh` (Release build with warnings as errors, all test projects, frontend lint/type-check/build, golden-set validation): Application 385, API 42, Infrastructure 107, Integration 65.

Extra checks done once in the sandbox:

- **Container images**: `docker build` for both Dockerfiles, then `docker run`. The API answers `/health/live`, and the web image serves the page and proxies nothing (the browser calls the API directly).
- **Backup scripts**: backup of a migrated scratch database with one document, restore into a second database (row present, originals unpacked, manifest OK), restore with a wrong passphrase (exit 1, nothing written). This found a real bug in the first draft: `openssl enc` decryption defaulted to 10 000 PBKDF2 iterations while encryption used 200 000.

## Not changed on purpose

- Extraction still holds the whole extracted text in memory. The cap limits what is stored and embedded. True streaming ingestion is a separate redesign (ADR-0018 D2).
- Deleting the current version does not revive the previous one. Upload the old file again if needed (ADR-0018 D3).
- No full `docker compose` stack for API and web. Compose stays database-only; the images are for a self-hosted deployment (ADR-0018 D4).

## User steps

- No new required configuration. Existing databases pick up the `AddDocumentVersioning` migration automatically on start.
- Optional: backup passphrase and a backup schedule (see [backup-restore.md](backup-restore.md)).
- Optional: to publish images, push a tag such as `git tag v1.14.0 && git push origin v1.14.0`.
