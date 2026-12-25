# ADR-0017: Local API token and the Quarantined status

- Status: Accepted (Phase 13, Vault spec gaps)
- Relates to: [ADR-0001](0001-modular-monolith.md) (single host), [ADR-0015](0015-privacy-modes-and-cloud-consent.md) (D4 deferred the token), [ADR-0013](0013-ocr-and-table-extraction.md) (failed vs. retryable ingestion)

## Context

Two Vault requirements were open:

- **§8.1 "Unauthorised API access":** "Authentication on the API even for single-user use (local token or OIDC); bind to localhost by default". ADR-0015 D4 deferred it: the API binds to localhost with `AllowedHosts=localhost` and CORS limited to the frontend, which stops remote and cross-site use, but any other process on the machine can call it.
- **§5.2 / §6.2 ingestion lifecycle:** "terminal side states Failed and Quarantined (e.g. password-protected or unreadable file)"; "Password-protected files: Quarantine and prompt the user". Password-protected files were already quarantined, but nothing proved it, and damaged PDFs and Word files ended as *Failed* (retryable) although retrying them can never succeed.

## Decisions

### D1 – A local bearer token, configured on the server

`Auth:ApiToken` (user secrets or `Auth__ApiToken`). When it is set, `ApiTokenMiddleware` rejects every `/api` request without the token with `401` ProblemDetails and `WWW-Authenticate: Bearer`:

- the token is accepted as `Authorization: Bearer <token>` or `X-Api-Token: <token>`; surrounding whitespace is ignored;
- both sides are compared as SHA-256 hashes with `CryptographicOperations.FixedTimeEquals`, so neither the length nor the first differing byte of the token leaks through timing;
- health checks (`/health/live`, `/health/ready`), CORS preflight (`OPTIONS`) and the Swagger UI page stay open, so monitoring and the browser keep working;
- a token shorter than 16 characters fails at startup; an empty value disables the check (the API still only listens on localhost, and startup logs a warning).

The token is never logged or returned by any endpoint. The 401 message says how to fix it, not what the token is.

The frontend keeps the token in `localStorage` (`vault-api-token`) only, sends it with every request including the SSE streams, and has an "API token" field in the header to set or remove it. It is not put in a URL, cookie or the build.

### D2 – Quarantined is the terminal state for files that cannot be read

| Situation | Before | Now |
|---|---|---|
| Password-protected PDF or Word file | Quarantined | Quarantined (now covered by integration tests with a real encrypted PDF) |
| Damaged or fake PDF, or a `.doc`/non-Word `.docx` | Failed (reindexable) | Quarantined, with a reason that says to save the file again and upload the new copy |

Quarantined documents keep their stored file and can be viewed and deleted, but `CanReindex` excludes them, so `POST /api/documents/{id}/reindex` returns `409` instead of failing again. The documents table shows the reason plus a short instruction ("Fix the file (for a password-protected PDF, save it again without the password), then upload the new copy. Delete removes this one."). Failed stays for problems that a reindex can fix (OCR unavailable or timed out, embedding provider down, unexpected errors).

## Consequences

- With a token set, the CLI evaluation runner, `curl` and scripts must send the header; the evaluation runner talks to the services directly (not over HTTP), so it is unaffected.
- Losing the token means setting a new one; there is no token store, because the server only knows the configured value.
- Other local processes without the token can still call `/health/*`; these expose no document data.
- OIDC is not implemented; the spec allows either.
- Tests: `ApiTokenTests` (401 with and without wrong tokens, both header forms, health and preflight open, empty token disables, short token refused at startup, header parsing), `QuarantineTests` (encrypted PDF fixture, broken Word file, reindex 409, not searchable), and the two older corrupt-file tests now expect Quarantined.
