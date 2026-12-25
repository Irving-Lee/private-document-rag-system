# ADR-0016: Evidence threshold, answer confidence, conflict rule and advice note

- Status: Accepted (Phase 12, Vault spec gaps)
- Relates to: [ADR-0009](0009-hybrid-search.md) (scores), [ADR-0010](0010-answers-with-verified-citations.md) (answers), [ADR-0011](0011-follow-up-conversations.md) (conversations), [ADR-0015](0015-privacy-modes-and-cloud-consent.md) (restricted types)

## Context

A check of the original Vault spec against the code found four query-pipeline requirements that were not implemented yet:

- **§7.1 evidence check**: "if the best score is below a threshold, return a NoEvidence result without calling the LLM" (also FR-6, refuse when retrieved evidence is insufficient). Until now the model was only skipped when *no* chunk matched at all; any weak match went into the prompt.
- **§7.2**: "when documents conflict (e.g. an old and a renewed policy), surface both with their dates" and "never present output as legal, medical or financial advice; add a short note for those document types". The system prompt said nothing about conflicts and the UI had no advice note.
- **§11**: the answer response carries a `confidence` field (`"confidence": "high"` in the example response).

## Decisions

### D1 – Evidence threshold on the best vector similarity

`Chat:MinEvidenceSimilarity` (default 0.45). After hybrid search, the best result's cosine similarity is `1 - VectorDistance` of the top hit (pgvector `<=>` distance), rounded to 4 decimals. When there are sources and that similarity is below the threshold, `AnswerService` and `ConversationAnswerService` do not call the model:

- answer text: "No relevant passages were found in your documents for this question."
- notice: "The closest passages were too weak to answer from, so the model was not asked."
- `found: false`, `confidence: "none"`, no sources.

With *no* sources the behaviour is unchanged (`PromptBuilder.NotFoundAnswer`, "No matching documents were found.", or the ADR-0015 restricted-documents notice). Restricted passages are removed (ADR-0015) before the check, so the threshold applies to what the model would actually see. Keyword-only results have no vector distance and are accepted; `MinEvidenceSimilarity = 0` turns the check off. Setting it above 0.55 or so starts skipping answerable questions (see Consequences).

### D2 – Confidence from retrieval signals

`confidence` is deterministic and computed from signals Vault already has; it does not describe whether the answer is true:

```text
confidence = none    if not found
             medium  if the best hit has no similarity (keyword-only mode)
             high    if similarity >= Chat:HighConfidenceSimilarity  (default 0.60)
             medium  if similarity >= Chat:MediumConfidenceSimilarity (default 0.45)
             low     otherwise
```

`AnswerResponseDto.confidence` is returned by `POST /api/ask` and the `done` event of `/api/ask/stream`. `ConversationAnswerDto.confidence` covers live conversation answers. Stored conversation messages do not keep a confidence column (it would need a migration for a derived value that can be recomputed); the chat UI shows the badge on live answers only. The chat shows a coloured badge (high green, medium amber, low red).

### D3 – Conflicting versions: prompt rule plus a golden item

System prompt rule 8 (the untrusted-data rule moves to 9): "If sources disagree (for example two versions of the same document with different values), give each version with its date and say which is newer; never silently pick one." The golden set gains an older synthetic policy (`car-insurance-2022.md`, policy start 2022-07-15, excess 350 euro) next to the 2024 policy (400 euro) and one `conflict` item that expects both values. `ExpectedAnswer.AlsoDocuments` lists the older versions, so validation accepts answer terms that come from them; retrieval relevance (Recall) still uses the current document.

Each source header now carries the document date, e.g. `[1] car-insurance.md (Insurance, 2024-01-01, p. 1, Excess)`, so the model can name which version is newer. A second worked example shows a question about two conflicting policies answered with both values and their dates, like the Phase 11 glass-cover example.

### D4 – Advice note added by the server

The model is not asked to add a disclaimer (it could forget it). `AnswerAdvice.For(citedDocTypes)` looks at the document types of the *cited* sources:

- Medical or Tax (the Restricted types of ADR-0015): "This is a summary of your documents, not medical or tax advice."
- Contract or Lease: "This is a summary of your documents, not legal advice."
- both kinds cited: both sentences; otherwise `null`.

`AnswerResponseDto.advice` is set for `/api/ask`; conversation messages compute it from their stored sources, so history shows it too. The chat renders it as a small italic paragraph under the answer.

## Consequences

Calibration used the 93-item golden set with bge-m3 (retrieval-only run, top-hit similarity):

| Group | n | Range | Median |
|---|---|---|---|
| Answerable | 73 | 0.466 – 0.744 | 0.613 |
| Unanswerable (no answer in the corpus) | 12 | 0.464 – 0.664 | 0.512 |

The distributions overlap almost completely: a question with no answer in the documents ("What is the Wi-Fi password?") still finds topically similar passages. So the threshold is a **floor against unrelated queries**, not a way to detect unanswerable ones; that stays the job of prompt rule 4 and was already 12/12 correct. The default 0.45 sits just below the lowest answerable item, so on this corpus the check never skipped an answerable question and only rejects genuinely unrelated text. "high" covers about half of the answerable items (>= 0.60).

The thresholds depend on the embedding model (bge-m3) and are configuration, not code; switching to another embedding model needs a new calibration. Confidence says "the retrieval matched strongly", not "the answer is right": a high badge on a wrong answer is possible, and the evaluation records each item's confidence so the bands can be checked against correctness.

Tests: unit tests for `HasEvidence`, `TopSimilarity`, `Confidence`, `AnswerAdvice.For`, the options validation, prompt rules 8 and 9, the `alsoDocuments` validation and the weak-passage skip in `ChatTests`; the evaluation records `topSimilarity` and `confidence` per item.
