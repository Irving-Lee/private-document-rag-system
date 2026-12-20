# ADR-0006: Encryption at rest

- Status: Proposed (not implemented)
- Date: 2026-12-20

## Context

Vault stores sensitive documents on disk (`storage/documents`) and extracted text and chunks in PostgreSQL. Today both are plaintext protected only by filesystem permissions. Options: full-disk/file-system encryption managed by the OS, application-level envelope encryption of each file with AES-GCM, and PostgreSQL Transparent Data Encryption or extension-based column encryption (pgcrypto / SQLCipher-like approaches).

## Decision (proposed)

Use application-level envelope encryption for document files: a per-file random data key encrypts the bytes with AES-256-GCM; the data key is wrapped by a master key that comes from a user secret or OS key store (never from source control). Store only the wrapped key and nonce in `documents`. Database backups rely on an encrypted volume for extracted text initially; column-level encryption of chunk text is evaluated once search is added, because encrypted text cannot be indexed by PostgreSQL full-text search.

## Consequences

Files are protected even if a laptop is lost or a storage directory is copied; key rotation is possible by rewrapping data keys. The cost is a key-management surface (where the master key lives, recovery if it is lost) and the need to decrypt before extraction, which slightly complicates reindex and future OCR. The existing `Quarantined` status and stored files are unaffected because decryption happens in the ingestion pipeline.
