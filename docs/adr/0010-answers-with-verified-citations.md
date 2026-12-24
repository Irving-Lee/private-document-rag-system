# ADR-0010: Answers with verified citations from a local model

- Status: Accepted (2026-12-22, Phase 6); implemented and merged 2026-12-22
- Date: 2026-12-22
- Relates to: [ADR-0003](0003-local-first-llm.md) (local-first LLM), [ADR-0009](0009-hybrid-search.md) (retrieval), [ADR-0002](0002-vector-store-pgvector.md) (pgvector)

## Context

Phase 5 gives ranked passages (hybrid search). Users want an answer to a question ("What is the monthly rent and when is it due?"), not a list of chunks, and they must be able to check every statement against their own document. Language models hallucinate, so the answer is only trustworthy if each claim points to a real passage.

The system is single-user, local-first (ADR-0003): document text must not leave the machine, and answers must work with what a normal laptop can run.

## Decisions

### D1 – Default model: `qwen2.5:7b-instruct` via Ollama

Ollama is already the default for embeddings (bge-m3), so there is one local runtime. Qwen2.5 7B instruct is strong at English document questions and runs on a 16 GB machine (CPU is slow but workable; about 15–30 tokens/s on a recent laptop CPU). `Chat:Model` and `Chat:Endpoint` allow any other Ollama model. Gemini stays an embedding option only; a cloud answer model is out of scope because the prompt contains private document text.

Amendment (Phase 11): 7B stays the default. On the same 72 answerable golden-set questions, `qwen2.5:14b-instruct` scored the same correctness (0.955) and required-facts accuracy, refused the same questions, and took about twice as long per answer on CPU (p50 91 s against 49 s in the loaded sandbox), so it is documented as the accuracy option in [docs/setup.md](../setup.md) instead of becoming the default. Accuracy was raised with prompt rules instead (answer when a source states or implies the answer, answer for the case asked about, no unrequested detail; see [docs/phase-11.md](../phase-11.md)).

### D2 – Retrieval-augmented answering over Phase 5 search

`POST /api/ask` takes the question plus the same optional filters as search (`top`, `docTypes`, `tags`, `documentDateFrom/To`). `AnswerService` runs hybrid search, takes the top `Chat:ContextTop` (8) results, numbers them and fills a character budget (`Chat:MaxContextCharacters`, 12 000). This keeps the prompt inside a 7B model's usable context and keeps answers fast on CPU. No new index and no new storage.

### D3 – Citations are verified server-side

The system prompt requires `[n]` markers for every statement and the exact sentence "I could not find an answer to this question in your documents." for missing answers. `PromptBuilder.ProcessAnswer` then keeps only markers that point to an offered source, removes invented ones, and renumbers them 1..k in order of first appearance. The response lists exactly the cited sources (`sources[]`), so the UI never shows a citation without its passage. An answer that is empty or the "not found" sentence returns `found: false` and no sources.

### D4 – Streaming with server-sent events, and a non-streaming endpoint

`POST /api/ask/stream` streams `delta` events (text pieces), then one `done` event with the same JSON as `POST /api/ask`, or an `error` event if the model fails after streaming began. Local models take seconds to first token, so streaming keeps the UI responsive. Errors before the first byte keep their HTTP status (`400` validation, `503` model unavailable) as ProblemDetails. `POST /api/ask` exists for scripts and tests.

### D5 – The model is never called without matching passages

If search returns no chunk that fits the budget, the answer is the not-found sentence with `found: false`, without waiting for the model. When search fell back to keyword-only, its notice is passed through.

### D6 – Privacy and logging

Prompts and answers are not logged: the API logs counts, mode, duration and model name only. The model runs locally on loopback Ollama; error messages never include prompt text. Ollama uses `keep_alive` (default `10m`) so the model stays loaded between questions.

### D7 – No conversation history in v1 (superseded by [ADR-0011](0011-follow-up-conversations.md), Phase 7)

Each question is independent. Multi-turn chat (history, follow-up questions) needs a session store and a different UI; it is planned as a later phase. The frontend keeps the question text so the user can rephrase.

## Consequences

- Answering needs Ollama running with the chat model pulled; otherwise the API answers `503` with a clear message (`Chat:Enabled=false` also answers `503`). Search keeps working.
- A 7B model can still misread a passage; the citations make errors checkable, they do not remove them. An evaluation harness (M2) is still needed to measure answer quality.
- First answer after idle loads the model into memory (several seconds to a minute on CPU); `Chat:TimeoutSeconds` (300) covers that.
- Verified citations are cheap and deterministic; semantic entailment checks are deliberately out of scope.
