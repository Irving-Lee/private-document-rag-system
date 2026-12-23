# Phase 10 (M4): Privacy hardening

M4 closes the gaps Vault section 8.1 lists for a personal document vault: documents leaking to cloud providers, a misconfiguration that sends text off the machine without anyone noticing, restricted documents (medical, tax) reaching third parties, stored files readable by anyone with the disk, and no record of which chunks went to which model. The work was delivered in two pull requests: privacy modes with per-document cloud consent ([ADR-0015](adr/0015-privacy-modes-and-cloud-consent.md)), and file encryption, the query audit log and complete deletion ([ADR-0006](adr/0006-encryption-at-rest.md)).

## What is in the repository

| Path | Content |
|---|---|
| `backend/src/PrivateRag.Application/Configuration/PrivacyOptions.cs` | `Privacy:Mode` (`LocalOnly` default, `AllowCloud`) |
| `backend/src/PrivateRag.Application/Privacy/PrivacyPolicy.cs` | loopback endpoints, restricted types, cloud consent, startup problems |
| `backend/src/PrivateRag.Infrastructure/Privacy/PrivacyStartupValidator.cs` | refuses to start in LocalOnly mode with a cloud provider or a remote endpoint |
| `backend/src/PrivateRag.Application/Configuration/EncryptionOptions.cs` | `Encryption` settings, master key decoding, fail-fast validation |
| `backend/src/PrivateRag.Infrastructure/Encryption/FileEnvelope.cs` | `PRAE1` AES-256-GCM envelope |
| `backend/src/PrivateRag.Infrastructure/Storage/LocalFileStorage.cs` | encrypted saves, atomic rewrite, rotation, legacy plaintext |
| `backend/src/PrivateRag.Domain/Entities/QueryAudit.cs` | FR-8 audit record and its document links |
| `backend/src/PrivateRag.Application/Chat/AuditEntryFactory.cs` | builds the record from the context actually sent to the model |
| `backend/src/PrivateRag.Infrastructure/Audit/QueryAuditServices.cs` | audit writer and `GET /api/audit` query |
| `backend/src/PrivateRag.Application/Chat/ConversationSourceScrubber.cs` | removes a deleted document from stored answer sources |
| `backend/src/PrivateRag.Infrastructure/SystemStatus/EncryptionServices.cs`, `PrivacyStatusService.cs` | status, rotation and storage-check services |
| `backend/src/PrivateRag.Api/Controllers/AdminMaintenanceController.cs`, `AuditController.cs` | rotation and orphan deletion (loopback only), audit API |
| `backend/src/PrivateRag.Infrastructure/Migrations/*_AddDocumentCloudAllowed.cs`, `*_AddQueryAudit.cs` | `documents.cloud_allowed`, `query_audit`, `query_audit_documents` |
| tests | Application 351, Infrastructure 107, API 31, Integration 51 (privacy, encryption, audit, deletion) |

## Using it

1. Set the master key ([setup, section 2a](setup.md#2a-encryption-key-required-since-m4)) and apply the migrations. Nothing else changes for a LocalOnly setup.
2. Status page: the Privacy card shows the mode, models and endpoints, and the number of documents without vectors. The Documents list shows "No vectors (keyword-only search)" and the Chat shows a "Processed locally" badge.
3. Cloud opt-in: `Privacy:Mode=AllowCloud`, a cloud embedding provider, and the upload checkbox per document. Medical and Tax documents stay local whatever the checkbox says.
4. Audit: `curl -s "localhost:5000/api/audit?take=20"` shows question, filters, model, `wasCloudCall`, search mode, retrieved chunk ids and document ids. `documentId=` and `cloudOnly=true` filter it.
5. Housekeeping: `GET /api/system/storage-check` lists documents whose file is missing and stored files no document references; `POST /api/admin/storage/orphans/delete` removes the latter. `GET /api/system/encryption-status` counts encrypted, previous-key, plaintext and missing files; `POST /api/admin/encryption/rotate` re-encrypts everything with the current key.

## Validation

`validate.sh` (Release build with warnings as errors, all backend tests against PostgreSQL, no pending model changes, frontend lint and build) passed. CI runs the same on every pull request. New tests cover the envelope (round trip, tampering of ciphertext and header, unknown key, previous key), rotation, legacy plaintext upgrade, the startup guards, consent rules end to end through a cloud-configured host, audit writing for both answer paths, audit filters, deletion scrubbing of audit records and conversation sources, and the storage check.

## Limitations

- Database contents (extracted text, chunks, conversations, audit) are protected by OS disk encryption, not by column encryption: full-text search and pgvector need plaintext.
- No API token yet; the API stays on localhost and admin routes accept loopback callers only (see ADR-0015, D4).
- Rotation re-encrypts files in one request; for a large storage directory run it while Vault is idle.
- Deleting a document removes its sources from stored answers; citation markers `[n]` in the old answer text are left as text.
