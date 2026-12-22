# ADR-0011: Follow-up conversations with query rewriting

- Status: Accepted (2026-12-22, Phase 7); implemented and merged 2026-12-22
- Date: 2026-12-22
- Relates to: [ADR-0010](0010-answers-with-verified-citations.md) (answers with citations; its D7 "no conversation history" is superseded by this ADR), [ADR-0009](0009-hybrid-search.md) (retrieval), [ADR-0003](0003-local-first-llm.md) (local-first)

## Context

Phase 6 answers one question at a time. Users naturally ask follow-ups ("What is the monthly rent?" then "And when is it due?"). A follow-up alone is a poor search query: "And when is it due?" shares no meaningful words with the lease, so hybrid search returns nothing useful. The model also needs the earlier turns to resolve "it".

Vault is single-user and local-first (ADR-0003). Conversations must stay on the machine, survive a reload, and work with the same qwen2.5:7b-instruct model that is already needed for answers.

## Decisions

### D1 – Conversations are stored in PostgreSQL

Two tables: `conversations` (id, title, timestamps) and `conversation_messages` (id, conversation id, order, role `user`/`assistant`, content, and for user turns the search query actually used; for answers `found`, model, duration and the cited sources as JSON). EF Core, migration `AddConversations`, cascade delete. No new service and no file storage: the local database is already the single source of truth, and the API is stateless per request. `MaxMessagesPerConversation` (200) caps a conversation; a full conversation answers `409` so the prompt cannot grow without bound. The title is the first question (truncated).

### D2 – Follow-ups are rewritten into a standalone question before search

`LlmQueryRewriter` (Application, Infrastructure-free) sends the last `Chat:RewriteHistoryMessages` (4) turns plus the follow-up to the same model with temperature 0 and its own timeout (`Chat:RewriteTimeoutSeconds`, 30). The prompt asks for one standalone search question that keeps the user's words and numbers. The result is then **validated** (`QueryRewriter.Clean/Reject`):

- trimmed, marker `[n]` and `Sources:` lines removed, quotes stripped, first line only;
- rejected when empty, longer than 200 characters or 30 words, when it contains citations or a not-found sentence, when it equals the follow-up (normalised: lower case, no punctuation/whitespace), or when a number in the follow-up (`\d+(?:[.,:]\d+)*`) is missing from the rewrite (protects "Clause 12", "1,450").

### D3 – Fallback instead of failure

Any rewrite failure (Ollama down, timeout, empty or rejected output) falls back to `followUp + " " + previous effective search query`, capped at 100 characters on a word boundary and 500 in total. Rewriting therefore never breaks a turn; the worst case is Phase 6 behaviour with a slightly longer query. Only the user's own cancellation is rethrown. The first turn of a conversation is never rewritten.

### D4 – The model sees recent history; citations stay per turn

The answer prompt is `system` + the last `Chat:HistoryMessages` (6) turns (trimmed oldest-first to `Chat:MaxHistoryCharacters`, 4 000) + the current numbered sources and question, so the model sees a normal chat history and can resolve pronouns. Rule 6 of the system prompt tells it to use earlier answers as context only. History text has `[n]` markers stripped, so it can never "cite" an earlier answer; only the current passages are numbered, and `PromptBuilder.ProcessAnswer` verifies citations against them exactly as in Phase 6. Each answer stores its own sources.

### D5 – One streaming endpoint with a `meta` event

`POST /api/conversations/{id}/stream` emits `meta` (`searchQuery`, `rewritten`, `fallback`) first, so the UI can show what was searched before the model speaks, then `delta`, then `done` (the persisted user and assistant messages) or `error`. A non-streaming `POST /api/conversations/{id}/ask` returns the same body for scripts and tests. The stateless `/api/ask` endpoints stay for one-off questions.

### D6 – Persistence of a turn

The user message and the answer are written together when the answer completes (one `SaveChanges`, one implicit transaction), so a stopped or failed turn leaves the conversation unchanged and can simply be retried. The title is the first question as one line, at most 80 characters. The frontend keeps its optimistic bubble only during streaming.

### D7 – The Ask section is replaced by a Chat section

The UI shows a conversation list (New chat, select, delete with `×`), the thread with user and assistant bubbles, per-answer citation chips and sources ("Show full chunk"), "Searched for: …" under a user turn when the query was rewritten or fell back, a Stop button, and reloads the thread from the server, so a page refresh keeps the conversation. Type and tag filters apply to the next question. The footer says conversations stay in the local database.

## Consequences

- A follow-up costs one extra model call (a short rewrite, usually well under a second with the model loaded). `Chat:RewriteFollowUps=false` switches to the deterministic fallback only.
- Conversation text is private data in the local database, like document text; it is never logged (counts and timings only) and never sent anywhere except loopback Ollama.
- The rewrite is heuristic; a rejected rewrite silently falls back, so quality degrades to Phase 6 rather than breaking.
- History is character-capped, not summarised; very long conversations still rely on the fallback query plus the last turns.
- Existing databases need the `AddConversations` migration (`dotnet ef database update`).

## Validation

Application tests cover rewrite cleaning/rejection, fallback rules, history selection and marker stripping, the service flow (rewrite, search, persist, `409` full, not-found), streaming events and cancellation; API tests cover the endpoints, `404`/`409`/`503` mapping and SSE framing; integration tests run a two-turn conversation against real PostgreSQL with a fake model (rewritten follow-up finds the rent clause and is persisted, a bad rewrite falls back); the opt-in `LiveConversationTests` (`PRIVATERAG_OLLAMA_TEST=1`) runs the same two turns with real qwen2.5.
