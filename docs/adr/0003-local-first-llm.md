# ADR-0003: Default LLM mode – local-first

- Status: Proposed (decide when answer generation is implemented)
- Date: 2026-12-20

## Context

Vault processes private legal, medical and financial documents. Cloud LLM providers (for example Google Gemini) offer better quality, but every retrieved chunk sent to a provider leaves the machine. A local model via Ollama keeps all data on-device but is slower and may be less accurate for clause-level questions.

## Decision (proposed)

Make "local-first" the default: answer generation and embeddings run against a local Ollama instance, and cloud providers are opt-in per request or per workspace setting with a visible privacy warning. Introduce an `ILanguageModel` / `IEmbeddingModel` abstraction so providers are pluggable, and keep prompts and retrieved context in an audit-friendly log (redactable) for debugging.

## Consequences

Default behaviour satisfies the privacy goal; users who accept the trade-off can choose better quality. Local models require capable hardware, and embedding models must stay consistent per index (changing models requires re-embedding). The abstraction adds a small amount of indirection to every LLM call.
