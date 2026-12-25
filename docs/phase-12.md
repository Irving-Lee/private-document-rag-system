# Phase 12: Vault spec gaps – query pipeline

The original Vault specification (`PersonalDocumentRAG(Vault)—ProjectDocumentation.docx`) was checked against the code, function by function (FR-1 to FR-8, sections 5 to 8 and 11). Eleven requirements were missing or incomplete. This phase closes the four that concern the query pipeline; the other seven follow in later phases (API token, log-redaction test, `Quarantined` status for password-protected files, a cap on chunks per large file, deactivating old chunks when a newer version of the same file name is uploaded, a CI container image on git tags, and a backup/restore test).

| Gap | Spec | Change |
|---|---|---|
| 1 Evidence threshold | §7.1, FR-6 | Below `Chat:MinEvidenceSimilarity` (0.45) the model is not called |
| 2 Confidence | §11 | `confidence`: `high` / `medium` / `low` / `none` on every answer |
| 3 Conflicts | §7.2 | Prompt rule 8, dated source headers, a worked example, a golden-set conflict item |
| 4 Advice note | §7.2 | Server-added "not medical, tax or legal advice" note per answer and stored message |

Design and the calibration numbers: [ADR-0016](adr/0016-evidence-confidence-and-answer-guidance.md).

## What changed

| File | Change |
|---|---|
| `backend/src/PrivateRag.Application/Chat/ChatOptions.cs` | `MinEvidenceSimilarity` 0.45, `HighConfidenceSimilarity` 0.60, `MediumConfidenceSimilarity` 0.45; validation (0..1, high >= medium) |
| `backend/src/PrivateRag.Application/Chat/AnswerService.cs` | `PrepareAsync` returns the search outcome (`Prepared`); `HasEvidence`, `TopSimilarity`, `Confidence`; the model is skipped for weak passages in `AskAsync` and `StreamAsync`; `NoEvidenceAnswer` / `NoEvidenceNotice`; any specific notice is kept |
| `backend/src/PrivateRag.Application/Chat/ConversationAnswerService.cs` | Same rules for follow-up conversations; `CompleteAsync` computes confidence |
| `backend/src/PrivateRag.Application/Chat/AnswerAdvice.cs` (new) | Advice note from the cited document types |
| `backend/src/PrivateRag.Application/Chat/PromptBuilder.cs` | Rule 8 (conflicts, both versions with their dates), untrusted-data rule becomes 9; document date in the source header; second worked example (conflicting policies) |
| `AnswerResponseDto` / `ConversationDtos` / `ConversationsController` | `confidence` and `advice` fields; stored messages compute `advice` from their sources |
| `GoldenSet` / evaluation | `ExpectedAnswer.AlsoDocuments` for conflict items; per-item `topSimilarity` (retrieval mode) and `confidence` (answer mode) recorded |
| Frontend (`ask.ts`, `chat.ts`, `ChatSection.tsx`, `globals.css`) | Types, confidence badge (green/amber/red) and advice paragraph |

### Behaviour

- **Weak passages** – when at least one passage matched but the best vector hit is below the threshold, the answer is "No relevant passages were found in your documents for this question.", the notice says the model was not asked, `found` is false and `confidence` is `none`. No passages at all behaves as before (not-found answer, "no matching documents" or the restricted-documents notice). Keyword-only results are accepted, because they have no similarity. `Chat:MinEvidenceSimilarity=0` turns the check off.
- **Confidence** – `none` when not found; `medium` in keyword-only mode; otherwise `high` at or above 0.60, `medium` at or above 0.45, `low` below. It is shown on live answers (the stateless `/api/ask` and live conversation answers). Stored conversation history does not keep a confidence value (no schema change for a derived number).
- **Conflicts** – each source header now carries the document date, e.g. `[1] car-insurance.md (Insurance, 2024-01-01, p. 1, Excess)`. Rule 8 tells the model to give each version with its date and say which is newer, and the second worked example shows it.
- **Advice note** – Medical or Tax citations get "This is a summary of your documents, not medical or tax advice."; Contract or Lease citations get "This is a summary of your documents, not legal advice."; both kinds cite both sentences; other types none. The server adds it, so the model cannot forget it.

## Golden set

New document `samples/eval/docs/car-insurance-2022.md` (synthetic, policy start 15 July 2022, damage excess 350 euro) next to `car-insurance.md` (1 January 2024, 400 euro), and the item `conflict-car-excess` (category `conflict`), which expects an answer with both values. `alsoDocuments` lets validation accept the 350 from the older version. The set now has 16 documents and 93 items (73 answerable, 12 unanswerable, 8 follow-up).

Retrieval baseline regenerated (`samples/eval/baseline-retrieval.json`, used by CI): Recall@1 0.848, Recall@3 0.987, Recall@8 1.000, MRR 0.912 on 93 items.

## Calibration

From a retrieval-only run (top-hit similarity = 1 − cosine distance, bge-m3):

| Group | n | Range | Median |
|---|---|---|---|
| Answerable | 73 | 0.466 – 0.744 | 0.613 |
| Unanswerable | 12 | 0.464 – 0.664 | 0.512 |

The two groups overlap, so no threshold can tell them apart; the 7B model's refusal (rule 4) remains the mechanism for unanswerable questions (12/12 correct). The default 0.45 is just below the lowest answerable item, so it rejects only genuinely unrelated text. 0.60 for `high` covers about half of the answerable items.

## Evaluation

Full 93-item answer run with qwen2.5:7b-instruct, bge-m3 and the LLM judge (`samples/eval/baseline.json`), compared with the Phase 11 baseline (92 items):

| Metric | Phase 11 (92 items) | Phase 12 (93 items) |
|---|---|---|
| Answer correctness | 0.961 | 0.936 |
| Faithfulness | 0.947 | 0.949 |
| Facts accuracy | 0.962 | 0.950 |
| Refusal accuracy | 1.000 (12/12) | 1.000 (12/12) |
| Rewrite accuracy | 1.000 | 1.000 |
| Recall@1 (full mode) | 0.900 | 0.889 |
| Answer p50 | 89 s | 107 s |

An intermediate run with only the conflict rule in the prompt (no dates in the source headers, no worked example) gave correctness 0.961, faithfulness 0.935 and facts 0.950; its conflict item answered with only the newer value (400 euro), so the dated source header and the worked example were added and the full set was run again (table above).

Of the 5 answerable items below correctness, three are 7B refusals (lease-small-repairs, home-empty, stream-rights) and two are judge calls (emp-notice marked incorrect for irrelevant citations, emp-noncompete marked incorrect although the judge calls it faithful and the restriction period was given). Refusals move between runs: the first run refused car-discount and car-abroad instead, and the intermediate run with rule 8 (before the dated headers and the worked example) measured correctness 0.961, so the difference from Phase 11 is the 7B's known run-to-run variation (±2–3 items), not a systematic effect of the new rule. The conflict item answers the newer value (400 euro, judged correct) but does not mention the older one, although both documents were retrieved (the 2024 and 2022 policies are the top two vector hits) and the prompt shows both with their dates; the deterministic facts check therefore fails it. The 7B model does not follow the conflict instruction reliably; the rule, the dated headers and the worked example stay in place, and `qwen2.5:14b` (documented in Phase 11 as the accuracy option) was not re-tested here because it is no longer pulled in the build environment. Confidence tracked correctness on this run: `high` 47 of 48 correct, `medium` 27 of 30; every refused answer was `none`.

## What is not in this phase

The remaining Vault gaps (API token authentication, a log-redaction test, `Quarantined` for password-protected PDFs, a chunk cap per large file, versioning by file name, a CI container image on git tags, backup/restore) and the documented limitation that the database content itself is not encrypted (only the stored files are) are tracked for the next phases.
