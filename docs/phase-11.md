# Phase 11: Answer accuracy

Phase 9 accepted answer correctness of 0.889 (85 items, before the Word files) with a plan to improve it later. This phase measures the current system on the full 15-document, 92-item golden set, tunes the answer prompt against the failures that measurement shows, adds qwen2.5:14b as a documented larger-model option, and records a new full baseline.

Branch: `phase-11/answer-accuracy`.

## Step 0: Full 92-item baseline with qwen2.5:7b-instruct

Run 2026-12-23 with `bge-m3` and `qwen2.5:7b-instruct` in the development sandbox (CPU only):

```
Encryption__MasterKey=<key> PRIVATERAG_EVAL_CONNECTION="Host=localhost;Port=5432;Database=private_rag_eval;Username=appuser;Password=apppassword" \
dotnet run --project backend/tests/PrivateRag.Evaluation -c Release -- --baseline samples/eval/baseline.json --write-baseline --results eval-results.json
```

92 items (72 answerable, 12 unanswerable, 8 follow-up), 0 errors, 0 undecided by the judge, 4 936 s. The result replaces `samples/eval/baseline.json`; the previous 85-item baseline is kept as `samples/eval/baseline-phase9.json`.

| Metric | Value | Target (Vault roadmap) | Status |
|---|---|---|---|
| Recall@1 | 0.900 | – | |
| Recall@3 | 0.988 | – | |
| Recall@8 | 1.000 | ≥ 0.90 | met |
| MRR | 0.942 | tracked | |
| Refusal accuracy | 1.000 (12 of 12) | ≥ 0.95 | met |
| Required-facts accuracy | 0.937 (74 of 79) | – | |
| Answer correctness | 0.946 (70 of 74 judged) | ≥ 0.85 | met |
| Faithfulness | 0.932 (69 of 74 judged) | ≥ 0.95 | not met |
| Follow-up rewrite accuracy | 1.000 (8 of 8) | tracked | |
| Search latency | p50 8.2 s, p95 8.9 s | – | sandbox load (two answers ran in parallel with every search); Phase 9 recorded 220 ms |
| Answer latency | p50 49.4 s, p95 104.2 s | – | sandbox CPU; Phase 8 recorded 5.7 s |

Compared with Phase 9 (85 items): answer correctness rose from 0.889 to 0.946 and facts accuracy held (0.946 → 0.937 on 5 more checked items); faithfulness was 0.917. The new Word and injection items did not lower the result: all 4 Word items, all 3 injection items and all 4 OCR items were answered correctly.

## Failure breakdown

74 answerable and follow-up items were judged. The 4 correctness misses and the 5 faithfulness misses fall into three groups; none is a retrieval failure (every expected passage was in the top 8, and 8 of 80 checked items were at rank 2–5 but still answered correctly).

| Group | Items | What happened | Tuning target (step 1) |
|---|---|---|---|
| Answered "I could not find an answer" although the expected passage ranked first | `home-empty`, `car-excess`, `car-discount`, `stream-rights`, `table-travel-excess` (and `car-abroad`, which has no expected terms and is not scored) | The 7B model chose the refusal sentence even though the passage it was given stated the fact (for example "The excess for collision and damage claims is 400 euro" for `car-excess`; "we answer requests within 30 days" for `stream-rights`). `home-empty` needs a small inference: the exclusion applies to more than 60 consecutive days. Refusal accuracy is 1.000, so the model is too cautious, not too willing. | Tell the model to answer when a passage states the fact, even if worded differently, and to reserve the refusal sentence for when no passage contains the answer |
| Extra or unsupported detail | `lease-rent` (future rent rises not asked for), `fiber-end` ("continues month to month" not in the passage), `fu-home-water` ("100 euro" not in any passage) | The model adds plausible but unrequested facts, or invents a figure. | Answer only what was asked; copy every number exactly from a passage |
| Judge wording vs. cited source | `emp-vacation` (correct "25 holiday days", judge says the cited passages do not state it), `emp-notice` (judge reason does not match the reference), `hb-password` (correct "14 characters", judge notes the reference wording) | Borderline judge verdicts on correct answers. `emp-vacation` also suggests the statement was cited to a source that does not contain it. | Re-read after step 1; fix golden wording or citation choice only if it repeats |

Other observations:

- The query rewriter timed out 3 times (30 s limit) under sandbox CPU load; the deterministic fallback produced correct queries, so rewrite accuracy stayed 1.000. Not a code problem.
- Unanswerable items (12 of 12 refused) include the 3 injection items; the newsletter with hidden characters was still correctly handled.
