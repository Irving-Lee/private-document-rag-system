# Phase 6 – Answers with citations

Phase 6 turns search results into answers. The user asks a question, a local model reads the best matching passages and writes a short answer in which every statement carries a `[n]` marker; the server keeps only markers that point to a real passage and returns those passages as sources. See [ADR-0010](adr/0010-answers-with-verified-citations.md) for the decisions.

## How it works

```text
question (+ filters)
   → AnswerService (Application)
       → SearchService (Phase 5, hybrid RRF)
       → PromptBuilder.SelectContext  top 8, ≤ 12 000 characters, numbered [1]..[n]
       → IChatModel.StreamAsync / CompleteAsync   (Ollama /api/chat, qwen2.5:7b-instruct)
       → PromptBuilder.ProcessAnswer  keep real [n] only, renumber 1..k
   → answer + found + cited sources
```

- No matching passage: the model is not called, the answer is "I could not find an answer to this question in your documents." with `found: false`.
- The model's "not found" sentence is recognised (whitespace/quote insensitive) and also gives `found: false`.
- `top` may be 1..`Chat:ContextTop` (8).

## API

| Method | Route | Result |
|---|---|---|
| `POST` | `/api/ask` | `200 { answer, found, notice, searchMode, model, tookMs, sources[] }`; `400` invalid question/top/filters; `503` model disabled or unreachable |
| `POST` | `/api/ask/stream` | `text/event-stream`: `delta` (`{"text":"..."}`) … then `done` (the `/api/ask` body) or `error` (`{"detail":"..."}`); `400`/`503` ProblemDetails if it fails before the first event |
| `GET` | `/api/system/llm-status` | `200 { enabled, model, endpoint, reachable }` (`reachable` is null when disabled) |

Each source: `number`, `chunkId`, `documentId`, `documentName`, `docType`, `pageStart`, `pageEnd`, `sectionPath`, `snippet`, `text`.

Example:

```bash
curl -N http://localhost:5000/api/ask/stream -H "Content-Type: application/json" \
  -d '{"question": "What is the monthly rent and when is it due?", "tags": ["lease"]}'
```

## Settings (`Chat` section)

| Setting | Default | Meaning |
|---|---|---|
| `Chat:Enabled` | `false` | register the model; `false` answers `503` with instructions |
| `Chat:Model` | `qwen2.5:7b-instruct` | any model `ollama list` shows |
| `Chat:Endpoint` | `http://localhost:11434` | Ollama base URL |
| `Chat:TimeoutSeconds` | `300` | includes the first load of the model into memory |
| `Chat:MaxRetries` | `2` | retries for transient errors (non-streaming; streaming only before the first token) |
| `Chat:KeepAlive` | `10m` | how long Ollama keeps the model loaded |
| `Chat:Temperature` | `0.2` | low: factual answers |
| `Chat:ContextTop` | `8` | passages offered to the model |
| `Chat:MaxContextCharacters` | `12000` | character budget for those passages |

## Frontend

The "Ask your documents" section (above search) shows the model status, a question box with type and tag filters, the streamed answer with clickable citation chips (they scroll to the source), the cited passages with "Show full chunk", and a Stop button that aborts the request.

## Tests

| Suite | Coverage |
|---|---|
| `PrivateRag.Application.Tests` | options validation, prompt numbering and budget, citation verification (renumbering, invented markers dropped), not-found handling, no-results skips the model, streaming joins to the final answer |
| `PrivateRag.Infrastructure.Tests` | Ollama adapter: snake_case request, NDJSON stream, "pull it first" message on 404, transient retry, health check |
| `PrivateRag.Api.Tests` | `/api/ask` 200/400/503, SSE framing (`delta`…`done`, 503 before the first byte), `llm-status` |
| `PrivateRag.IntegrationTests` | real hybrid search + fake model: citation to the lease, model "not found", no results → no model call, SSE end to end; opt-in `LiveAnswerTests` with real qwen2.5 |

## Limitations

No conversation history or follow-up questions; no reranker; answers are only as good as the retrieved passages (the citations make mistakes checkable); CPU answers are slower than on a GPU; cloud models are out of scope.
