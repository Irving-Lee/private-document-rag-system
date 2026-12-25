# ADR-0015: Privacy modes and per-document cloud consent

- Status: Accepted (M4 privacy hardening)
- Relates to: [ADR-0003](0003-local-first-llm.md) (local-first), [ADR-0006](0006-encryption-at-rest.md) (encryption at rest), [ADR-0008](0008-structure-aware-chunking-and-embeddings.md) (embeddings)

## Context

Vault section 8.1 lists the threats the system must defend against: documents leaking to cloud providers, an operator misconfiguring a remote endpoint without noticing, and restricted documents (medical, tax, identity papers) being processed by third parties. The Gemini embedding provider was added in Phase 4 as an optional alternative to local Ollama; until now nothing stopped a configuration from sending every document to Google. Section 8.3 defines two data classes:

- **Restricted** – Medical, Tax (and identity documents): never leave the machine.
- **Confidential** – everything else: may use a cloud service only with explicit confirmation.

## Decisions

### D1 – A global privacy mode, default LocalOnly

`Privacy:Mode` is `LocalOnly` (default) or `AllowCloud`.

- **LocalOnly** – the host refuses to start when the embedding provider is `gemini` or when the embedding or answer endpoint is not a loopback address (localhost, 127.0.0.0/8, ::1). `PrivacyStartupValidator` (an `IHostedService`) checks this with the same `PrivacyPolicy` functions the runtime uses. A misconfiguration fails loudly instead of silently shipping private text to a cloud service.
- **AllowCloud** – cloud providers may be configured. Every document still needs its own consent (D2).

Defence in depth: `GeminiEmbeddingModel`'s constructor throws when it is created in LocalOnly mode, so even code that bypasses the startup check cannot use the cloud adapter.

### D2 – Per-document consent, stored on the document

`documents.cloud_allowed` (default `false`) records the uploader's consent, set with the form field `cloudAllowed` and shown on the upload form as "Allow this document to be sent to a cloud service". The ingestion pipeline skips cloud embedding when consent is missing or the type is Restricted (Medical, Tax):

```text
MaySendToCloud(mode, docType, allowsCloud) =
    mode == AllowCloud && allowsCloud && docType not in {Medical, Tax}
```

A skipped document is still ingested: chunks are stored, the document becomes `Ready` with `embedding_model_id = NULL`, and keyword search finds it (the vector side only matches rows of the current embedding model). The UI labels it "No vectors (keyword-only search)". Consent is per document on purpose: it is a single, auditable decision, not a dialog on every request.

Restricted text also stays away from a non-local answer model, whatever the mode: `Chat:Endpoint` may only be remote in `AllowCloud` mode, and then `PrivacyPolicy.MayAnswerFrom` removes Restricted passages from the context (and so from the prompt and the audit record) before the model is called. When nothing else matches, the model is not called and the user sees "Only restricted documents (Medical, Tax) matched, and they stay on this machine...". The conversation rewriter gets no earlier turns with a remote chat endpoint, because stored answers may quote Restricted documents. Passages from non-restricted documents still go to the remote model, as the global opt-in implies.

### D3 – Transparency

- `GET /api/system/privacy-status` reports the mode, the embedding and answer models, whether each endpoint is local, whether a cloud embedding provider is in use and how many documents have no vectors. It never returns keys or file paths.
- `AnswerResponseDto` and `ConversationAnswerDto` carry `processedLocally` (the answer endpoint is loopback); the chat shows a "Processed locally" badge.
- `DocumentSummaryDto` carries `cloudAllowed`.

### D4 – API token deferred

Section 8.1 also lists other devices on the LAN as a threat. The API binds to localhost with `AllowedHosts=localhost` and CORS limited to `http://localhost:3000`, which already blocks cross-site and remote browser use. An API token for the remaining cases (other local processes) was added in Phase 13: [ADR-0017](0017-api-token-and-quarantine.md); it does not change the privacy mode.

## Consequences

The default configuration cannot send document text anywhere but Ollama and Tesseract. In `AllowCloud` mode with a remote chat endpoint, answers never use Restricted documents. Operators who want a cloud model set `Privacy:Mode=AllowCloud`, tick the consent box per document and accept that Restricted types stay local. Documents without vectors use more CPU on keyword search but stay searchable. Gemini documents uploaded before this change have no consent flag; they must be re-uploaded (or their row updated deliberately) before they are embedded again in AllowCloud mode.
