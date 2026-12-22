# ADR-0003: Default LLM mode – local-first

- Status: Accepted for embeddings (2026-12-20, Phase 4) and for answer generation (2026-12-22, Phase 6, see [ADR-0010](0010-answers-with-verified-citations.md): local Ollama qwen2.5:7b-instruct)
- Date: 2026-12-20

## Context

Vault processes private legal, medical and financial documents. Cloud LLM providers (for example Google Gemini) offer better quality, but every retrieved chunk sent to a provider leaves the machine. A local model via Ollama keeps all data on-device but is slower and may be less accurate for clause-level questions.

## Decision

Make "local-first" the default: answer generation and embeddings run against a local Ollama instance, and cloud providers are opt-in per request or per workspace setting with a visible privacy warning. Introduce an `ILanguageModel` / `IEmbeddingModel` abstraction so providers are pluggable, and keep prompts and retrieved context in an audit-friendly log (redactable) for debugging.

Phase 4 applies this to embeddings: the default is `bge-m3` served by Ollama on `http://localhost:11434`; Gemini (`gemini-embedding-001`) is an opt-in provider that requires an API key in user secrets. Embedding is disabled by default until a provider is configured.

## Consequences

Default behaviour satisfies the privacy goal; users who accept the trade-off can choose better quality. Local models require capable hardware, and embedding models must stay consistent per index (changing models requires re-embedding). The abstraction adds a small amount of indirection to every LLM call.
