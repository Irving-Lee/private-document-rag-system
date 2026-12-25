# Phase 13: Vault spec gaps – API token and quarantine

This phase closes two more gaps from the Vault specification check (Phase 12 closed the four query-pipeline gaps). Five remain: a log-redaction test, a cap on chunks per large file, deactivating old chunks when a newer version of the same file name is uploaded, a CI container image on git tags, and a backup/restore test.

| Gap | Spec | Change |
|---|---|---|
| API token | §8.1 "Authentication on the API even for single-user use (local token or OIDC)" | `Auth:ApiToken`; every `/api` request needs `Authorization: Bearer` or `X-Api-Token` |
| `Quarantined` status | §5.2 terminal side states; §6.2 "Password-protected files: Quarantine and prompt the user" | Password-protected files were already quarantined (now tested with a real encrypted PDF); damaged PDF and Word files now end `Quarantined` instead of `Failed` |

Design and trade-offs: [ADR-0017](adr/0017-api-token-and-quarantine.md).

## What changed

| File | Change |
|---|---|
| `backend/src/PrivateRag.Api/Hosting/ApiTokenOptions.cs` (new) | `Auth:ApiToken`; trimmed; at least 16 characters when set |
| `backend/src/PrivateRag.Api/Hosting/ApiTokenMiddleware.cs` (new) | 401 ProblemDetails without a valid token; Bearer or `X-Api-Token`; SHA-256 + `FixedTimeEquals`; health checks and CORS preflight open |
| `backend/src/PrivateRag.Api/Program.cs` | Options with `ValidateOnStart`; middleware after CORS; startup log (enabled or disabled, never the token); Swagger "Authorize" button |
| `backend/src/PrivateRag.Infrastructure/TextExtraction/DocumentTextExtractor.cs` | Damaged or fake PDFs throw `CorruptDocumentException` (PdfPig errors other than encryption) |
| `backend/src/PrivateRag.Infrastructure/Ingestion/DocumentProcessor.cs` | `CorruptDocumentException` → `Quarantined` with a reason; the message tells the user to save the file again and upload the new copy |
| Frontend | `apiClient.ts` keeps the token in `localStorage` and adds it to every request (including the SSE streams and conversation create/delete); `ApiTokenField.tsx` in the header to set or remove it; the documents table shows the quarantine reason and what to do, without a Reindex button |

### Behaviour

- **With a token set:** requests without it get `401` with `WWW-Authenticate: Bearer` and a ProblemDetails body that explains how to set it. Wrong tokens, an empty `Bearer`, or a token with extra spaces are rejected; surrounding whitespace on a correct token is ignored. The token never appears in logs, responses or URLs.
- **Without a token:** behaviour is unchanged (localhost only); the backend logs a warning at startup. A token shorter than 16 characters stops startup with instructions.
- **Quarantine:** a password-protected PDF or Word file, a damaged PDF or a non-Word `.docx` ends `Quarantined` with the reason in `quarantineReason` and `errorMessage`. Quarantined is terminal: `POST /api/documents/{id}/reindex` returns `409`, the file stays stored (view and delete still work) and it is not searchable. `Failed` remains for problems a reindex can fix (OCR missing or timed out, embedding provider down).

## Tests

- `ApiTokenTests` (API, 9 cases): 401 without token (ProblemDetails, `WWW-Authenticate`, no token echoed), wrong token and empty Bearer rejected, correct token accepted as Bearer (with spaces) and as `X-Api-Token`, health and CORS preflight open, empty token disables the check, short token refused at startup, header parsing.
- `QuarantineTests` (integration, real PostgreSQL): the encrypted PDF fixture `locked-rent-notice.pdf` (1.6 KB, RC4-128, password `secret-password`, synthetic content, made with pypdf) ends `Quarantined` with the password reason, reindex `409`, not searchable; a broken `.docx` ends `Quarantined` as unreadable.
- Updated: `UploadCorruptPdf_IsQuarantinedAndCannotBeReindexed` (was `..._IsMarkedFailedAndCanBeReindexed`) and `Broken_Docx_IsQuarantinedWithClearMessageAndIsKept` (was `..._FailsWithClearMessageAndIsKept`).

## Validation

`bash scripts/validate.sh` green: build with warnings as errors; Application 377, Api 41, Infrastructure 107, Integration 60 tests; frontend lint, type check and production build; golden-set validation. CI: backend, frontend and retrieval evaluation.

## What is not in this phase

The remaining Vault gaps are listed at the top. Not covered on purpose: OIDC (the spec allows a local token *or* OIDC), rate limiting, and an audit entry for rejected API calls (the audit log covers queries, not authentication failures).
