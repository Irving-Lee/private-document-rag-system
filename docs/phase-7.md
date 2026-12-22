# Phase 7 – Follow-up conversations

Phase 7 makes Chat multi-turn. Each conversation is saved in PostgreSQL; a follow-up such as "And when is it due?" is rewritten into a standalone search question, the model sees the recent turns, and every answer still cites only the passages of its own turn. See [ADR-0011](adr/0011-follow-up-conversations.md) for the decisions.

## How it works

```text
POST /api/conversations/{id}/stream  { question, top, docTypes, tags, dates }
   → ConversationAnswerService (Application)
       → load conversation (404 if missing, 409 when 200 messages are reached)
       → turn 1: search query = question
         later: LlmQueryRewriter  last 4 messages + previous search query, temperature 0, 30 s timeout
                → Clean → Reject → fallback = follow-up + previous search query
       → SearchService (Phase 5)
       → messages = system + last 6 turns (≤ 4 000 chars, markers stripped) + numbered sources + question
       → IChatModel.StreamAsync  (meta → delta…)
       → PromptBuilder.ProcessAnswer  (verified [n], Phase 6)
       → store user and assistant message in one SaveChanges
   → SSE  meta → delta… → done   (or error)
```

## Query rewriting and fallback

The rewrite prompt: "You rewrite a follow-up message into one complete, standalone search question…", with rules to resolve "it"/"that", keep names, numbers, dates, amounts and clause numbers exactly, not answer, output one line of at most 30 words, and repeat an already standalone message unchanged. The model gets the last `Chat:RewriteHistoryMessages` (4) messages and the follow-up; the previous search query is passed separately for the fallback.

The output is cleaned (text after a "Standalone question:" label, first non-empty line, list/quote characters removed, citation markers removed) and rejected when:

| Reason | Example |
|---|---|
| empty | the model returned nothing |
| too long (> 200 characters or > 30 words) | the model explained instead of rewriting |
| looks like an answer with citations | "The rent is 1,450 euro [1]." |
| not-found answer | "I could not find an answer…" |
| unchanged follow-up | "And when is it due?" (already standalone or echo) |
| dropped number | follow-up "Clause 12?" → "What are the termination rules?" |

On any failure (Ollama down, timeout, rejected output) the fallback query is `follow-up + " " + previous search query` (the previous query is the one actually used, rewritten or not), capped at 100 characters on a word boundary, total ≤ 500. The turn always continues. The first turn is never rewritten. `meta.rewritten` / `meta.fallback` tell the UI, which shows "Searched for: …".

## API

| Method | Route | Result |
|---|---|---|
| `POST` | `/api/conversations` | `201` `{ id, title, createdAt, updatedAt, messageCount }` |
| `GET` | `/api/conversations` | `200` list, newest first (at most 200) |
| `GET` | `/api/conversations/{id}` | `200 { id, title, createdAt, updatedAt, messages[] }`; `404` |
| `DELETE` | `/api/conversations/{id}` | `204` (messages cascade); `404` |
| `POST` | `/api/conversations/{id}/ask` | `200 { conversationId, title, notice, question, answer }`; `400` invalid input, `404`, `409` full, `503` model disabled or unreachable |
| `POST` | `/api/conversations/{id}/stream` | `text/event-stream`: `meta` (`searchQuery`, `rewritten`, `fallback`), `delta` (`text`)…, then `done` (the `/ask` body) or `error` (`detail`); `400`/`404`/`409`/`503` ProblemDetails before the first event |

Each message: `id`, `role` (`user`/`assistant`), `content`, `searchQuery` (user: the query searched), `found`, `model`, `tookMs`, `createdAt`, `sources[]` (assistant: that answer's cited sources).

Example:

```bash
ID=$(curl -s -X POST http://localhost:5000/api/conversations | jq -r .id)
curl -sN http://localhost:5000/api/conversations/$ID/stream -H "Content-Type: application/json" \
  -d '{"question": "What is the monthly rent?", "tags": ["lease"]}'
curl -sN http://localhost:5000/api/conversations/$ID/stream -H "Content-Type: application/json" \
  -d '{"question": "And when is it due?", "tags": ["lease"]}'
```

The stateless `/api/ask` and `/api/ask/stream` endpoints stay for one-off questions.

## Settings (`Chat` section, Phase 7 additions)

| Setting | Default | Meaning |
|---|---|---|
| `Chat:HistoryMessages` | `6` | earlier turns given to the answer model |
| `Chat:MaxHistoryCharacters` | `4000` | character budget for that history (oldest dropped first) |
| `Chat:RewriteFollowUps` | `true` | `false` = deterministic fallback only, no rewrite call |
| `Chat:RewriteTimeoutSeconds` | `30` | timeout of one rewrite (the model is already loaded) |
| `Chat:RewriteHistoryMessages` | `4` | earlier turns given to the rewriter |
| `Chat:MaxMessagesPerConversation` | `200` | further questions answer `409` |

## Database

New tables `conversations` and `conversation_messages` (migration `AddConversations`). Apply with `dotnet ef database update --project ../PrivateRag.Infrastructure --startup-project .` from `backend/src/PrivateRag.Api` (see [setup](setup.md#3-database-migrations)). The answer's cited sources are stored as JSON with the message, so a reloaded conversation shows exactly what was cited.

## Frontend

The "Chat" section replaces "Ask your documents": a conversation list (New chat, select, delete `×`) and a thread with user and assistant bubbles, streamed answers, citation chips that scroll to that answer's sources ("Show full chunk"), "Searched for: …" under a user turn when the query was rewritten or fell back, model/duration line, Stop, and errors per action. The thread reloads from the server, so a page refresh keeps the conversation. Type and tag filters apply to the next question.

## Tests

| Suite | Coverage |
|---|---|
| `PrivateRag.Application.Tests` | 60 tests: conversation entity rules, rewrite cleaning and every reject reason, history selection and marker stripping, service flow (rewrite used, fallback, first turn not rewritten, not found, full → 409, missing → 404, persistence), streaming events, cancellation; `FallbackTests.cs` (22): fallback joins and caps (word-boundary and hard cut, room left by a long follow-up, too little room, over-long follow-up), whitespace collapsing, prefix check ignoring case/punctuation, never over 500 characters with blank edges; LLM fallback on unexpected exceptions, pre-cancelled requests, dropped numbers, label-only output, rewriter history window, noisy previous query, explanation after the question; the turn searches with the fallback and `meta` reports it |
| `PrivateRag.Api.Tests` | 7 tests: create/list/get/delete, `ask` 200/404/409/503, `stream` framing (`meta`…`done`, error before first byte keeps status) |
| `PrivateRag.IntegrationTests` | 3 tests with real PostgreSQL and a fake model: a two-turn conversation rewrites "And when is it due?" to the rent question, finds the rent clause and persists it; a bad rewrite falls back and still answers; delete removes the conversation and its messages. Opt-in `LiveConversationTests` (`PRIVATERAG_OLLAMA_TEST=1`) runs the same two turns with real qwen2.5 |

## Limitations

No summarisation of long conversations (history is character-capped); no editing or branching of messages; no streaming of the rewrite; the conversation list shows the newest 200.
