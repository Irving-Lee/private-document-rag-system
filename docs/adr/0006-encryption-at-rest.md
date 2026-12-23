# ADR-0006: Encryption at rest

- Status: Accepted (M4 privacy hardening)
- Date: 2026-12-20 (proposed), 2026-12-23 (accepted)
- Relates to: [ADR-0003](0003-local-first-llm.md) (local-first), [ADR-0015](0015-privacy-modes-and-cloud-consent.md) (privacy modes)

## Context

Vault stores sensitive documents on disk (`storage/documents`) and extracted text and chunks in PostgreSQL. Before M4 both were plaintext protected only by filesystem permissions. Options: full-disk/file-system encryption managed by the OS, application-level encryption of each file, and PostgreSQL Transparent Data Encryption or extension-based column encryption (pgcrypto).

## Decision

**Stored files are encrypted by the application; the database is protected by OS disk encryption.** Column encryption of the database was rejected: PostgreSQL full-text search and pgvector's HNSW index need plaintext, so encrypting chunk text would disable keyword and semantic search or force a separate index.

- **Files** – every stored file is written as `PRAE1 | key id (4) | nonce (12) | AES-256-GCM ciphertext | tag (16)`. The key id is the first 4 bytes of SHA-256(master key), so rotation knows which key a file needs; the magic and key id are authenticated as associated data, so neither can be altered without detection. A single master key (`Encryption:MasterKey`, base64 of 32 random bytes) is used instead of the per-file data keys proposed earlier: Vault stores whole files and never rewrites part of one, so the key-management surface stays small. `Encryption:PreviousMasterKey` allows rotation without downtime. With `Encryption:Enabled=true` (default) a missing or malformed key stops the host at startup.
- **Reads** – the ingestion worker decrypts into a private temporary file for the extractors (PdfPig, PDFium, Open XML, Tesseract) and deletes it afterwards. Files without the magic (written before encryption was enabled) are read as plaintext and encrypted in place after the first successful extraction.
- **Rotation** – `POST /api/admin/encryption/rotate` (loopback only) decrypts every file with any configured key and rewrites it with the current one, atomically (temporary file in the same directory, then rename). `GET /api/system/encryption-status` reports counts only.
- **Database** – file-system or full-disk encryption managed by the operator (BitLocker, FileVault, LUKS) protects the database files and PostgreSQL backups; `docs/setup.md` says so explicitly. An API token and column-level encryption for specific columns can be revisited if Vault ever moves to a shared server.

## Consequences

A lost or copied storage directory does not reveal document contents. Losing the master key makes stored files unreadable (documented in `docs/setup.md`, with recovery by re-upload). Decryption adds a few milliseconds per ingestion and one temporary plaintext file per document during extraction, deleted afterwards. Rotation needs the previous key until every file has been rewritten. Backup dumps of PostgreSQL remain plaintext and rely on disk encryption.
