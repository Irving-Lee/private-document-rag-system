# Phase 8: RAG evaluation harness

Phase 8 adds a golden set and a runner that measures retrieval, answers, refusals, follow-up rewriting and latency with the real local models. The design is in [ADR-0012](adr/0012-rag-evaluation-harness.md); this page explains how to run it, what it measures and what it does not.

## What is in the repository

| Path | Content |
|---|---|
| `samples/eval/docs/` | 10 synthetic documents (8 Markdown, 2 PDF); only invented names, amounts and domains |
| `samples/eval/make_pdfs.py` | Reproducible generator for the two PDFs (`renewal-letter-2025.pdf`, `tax-assessment-2023.pdf`) |
| `samples/eval/golden.json` | 73 items: 57 answerable, 9 unanswerable, 7 follow-up |
| `samples/eval/baseline.json` | Metrics of the recorded full run and its tolerances (local comparison) |
| `samples/eval/baseline-retrieval.json` | Metrics of a retrieval-only run (the CI gate) |
| `samples/eval/score_separation.py` | Evidence-threshold analysis (see below) |
| `backend/src/PrivateRag.Application/Evaluation/` | metrics maths, golden-set loading/validation, `AnswerJudge` |
| `backend/tests/PrivateRag.Evaluation/` | console runner (not a test project, so `dotnet test` skips it) |
| `backend/tests/PrivateRag.Application.Tests/EvaluationTests.cs` | 33 unit tests for the pieces above |

The golden set is validated against the documents before anything runs, so a mistyped evidence passage fails the run instead of scoring the system wrong.

## Running it on your machine

Nothing new to install: the harness uses the Ollama models the app already needs (`bge-m3`, `qwen2.5:7b-instruct`) and a separate, disposable database. Create that database once (your docker user can create extensions):

```bash
docker compose exec db psql -U appuser -d private_rag -c "CREATE DATABASE private_rag_eval OWNER appuser"
```

Then:

```bash
# 1. Check the golden set against the documents (no database, no models)
dotnet run --project backend/tests/PrivateRag.Evaluation -- --validate-only

# 2. Retrieval only: about 1 minute, only bge-m3 needed; fails (exit 1) on a retrieval regression
dotnet run --project backend/tests/PrivateRag.Evaluation -- --retrieval-only --baseline samples/eval/baseline-retrieval.json

# 3. Full run with answers and the LLM judge: 44 minutes on the 6-CPU machine used for the baseline (first run: longer, see ADR-0012), a few minutes on a GPU
dotnet run --project backend/tests/PrivateRag.Evaluation -- --baseline samples/eval/baseline.json --results eval-results.json
```

The database connection defaults to `Host=localhost;Port=5433;Database=private_rag_eval;Username=appuser;Password=apppassword` (the docker-compose port). Override it with `--connection "..."` or `PRIVATERAG_EVAL_CONNECTION`. `PRIVATERAG_OLLAMA_ENDPOINT`, `PRIVATERAG_EMBEDDING_MODEL` and `PRIVATERAG_CHAT_MODEL` override the model settings.

Every run starts from an empty schema: the runner drops and recreates the `public` schema of `private_rag_eval`, runs the migrations, uploads the 10 documents through the real ingestion pipeline and waits until they are `Ready`. Never point it at your main database.

### Options

| Option | Effect |
|---|---|
| `--validate-only` | check `golden.json` against the documents; no database or models |
| `--retrieval-only` | search metrics only; no chat model, follow-ups searched without rewriting |
| `--no-judge` | answers and deterministic checks, but no LLM judge |
| `--limit N`, `--type TYPE`, `--category NAME` | run a subset (e.g. `--limit 5 --type answerable` for a quick smoke test) |
| `--concurrency N` | items in parallel (default 2; use 1 on a CPU-only machine, parallel answers are slower there) |
| `--baseline FILE` | compare with a baseline and exit 1 on a regression |
| `--write-baseline` | write the run's metrics to FILE (used to create `samples/eval/baseline.json`) |
| `--results FILE` | results JSON plus a Markdown report (default `eval-results.json`, git-ignored) |

Exit codes: `0` ok, `1` regression against the baseline, `2` invalid arguments or golden set, `3` database or model failure.

## What is measured

| Metric | Definition |
|---|---|
| `recallAt1/3/8` | share of answerable and follow-up items with the chunk holding the expected evidence in the top 1/3/8 results |
| `mrr` | mean reciprocal rank of that chunk |
| `refusalAccuracy` | share of unanswerable items answered with "not found" |
| `factsAccuracy` | share of found answers containing every required number or phrase (deterministic) |
| `answerAccuracy` | share of judged answers that pass both the deterministic check and the LLM judge |
| `faithfulness` | share of found answers the judge rates as supported by their cited passages |
| `rewriteAccuracy` | share of follow-ups whose search query contains the expected terms |
| `searchP50Ms`/`searchP95Ms`, `answerP50Ms`/`answerP95Ms` | nearest-rank percentiles |

Targets from the Vault roadmap: Recall@8 ≥ 90 %, faithfulness ≥ 95 %, answer correctness ≥ 85 %, refusal accuracy ≥ 95 %, MRR and latency tracked. The baseline tolerances are 0.02 (retrieval) and 0.03 (answers).

## Baseline

Recorded 2026-12-22 with `bge-m3` and `qwen2.5:7b-instruct` (`samples/eval/baseline.json`). The run took 2 619 s; all 73 items ran without errors and the judge decided every answer.

| Metric | Value | Target (Vault roadmap) | Status |
|---|---|---|---|
| Recall@1 | 0.938 | – | |
| Recall@3 | 0.984 | – | |
| Recall@8 | 1.000 | ≥ 0.90 | met |
| MRR | 0.962 | tracked | |
| Refusal accuracy | 1.000 (9 of 9) | ≥ 0.95 | met |
| Required-facts accuracy | 0.952 | – | |
| Answer correctness | 0.934 (57 of 61 judged) | ≥ 0.85 | met |
| Faithfulness | 0.934 (57 of 61 judged) | ≥ 0.95 | not met as measured; 60 of 61 (98.4 %) after review |
| Follow-up rewrite accuracy | 1.000 (7 of 7) | tracked | |
| Search latency | p50 202 ms, p95 319 ms | – | |
| Answer latency | p50 5.7 s, p95 57.3 s | – | |

The seven items the run lists as failures, checked against the documents:

| Item | Measured | Review |
|---|---|---|
| `home-mould`, `home-empty`, `car-discount` | answered "not found" (retrieval rank 1) | genuine misses: the evidence is in the retrieved passage |
| `emp-notice`, `stream-rights`, `med-fasting`, `fu-home-water` | judge: incorrect | judge error: the answers state exactly the reference facts |
| `emp-notice`, `car-theft-excess`, `fu-home-water` | judge: not faithful | judge error: the claims are in the cited passages |
| `fu-fiber-end` | judge: not faithful | genuine: added the lease's "does not renew automatically" clause, which the renewal letter contradicts |

The full baseline stores the answer metrics for local comparison; `samples/eval/baseline-retrieval.json` (retrieval-only: Recall@1 0.905, Recall@3 0.984, Recall@8 1.000, MRR 0.946, search p50 360 ms, p95 553 ms) is what CI compares against. Tolerances are 0.05 for retrieval metrics and 0.03 for answer metrics: on 64 items one item is 0.016, and the approximate HNSW index reorders near-tied results by about one item between runs (three consecutive retrieval-only runs gave 0.905, 0.905 and 0.905 Recall@1; an earlier run gave 0.921).

## Evidence threshold (step 9)

Measured before deciding whether to add a minimum-score refusal (`samples/eval/score_separation.py`, after a retrieval run):

| Group | Top bge-m3 cosine similarity | n |
|---|---|---|
| Answerable and follow-up, expected document | median 0.5985, lowest 0.4537 | 64 |
| Unanswerable, any chunk | 0.4637 to 0.5857 | 9 |
| Top RRF score (search result) | 0.01639 (one candidate list only) for all 9 unanswerable and 35 of the 64 answerable items; about 0.031 to 0.033 (both lists) for the other 29 | 73 |

The two groups overlap almost completely: a threshold of 0.50 would wrongly refuse 7 answerable questions and still let 6 unanswerable ones through; 0.55 would wrongly refuse 19. The fused RRF score carries no usable signal for this either. So no minimum-score refusal was added; refusal stays model-based and is measured by `refusalAccuracy` (see [ADR-0012, D6](adr/0012-rag-evaluation-harness.md)).

## Continuous integration

The `evaluation` CI job starts `pgvector/pgvector:0.8.1-pg16` and `ollama/ollama:0.40.25` service containers, pulls `bge-m3`, runs `--validate-only`, then `--retrieval-only --baseline samples/eval/baseline-retrieval.json`, and uploads the results as a build artifact. It takes a few minutes. Answer metrics need the chat model, which is too slow for a CPU runner on every pull request, so full runs are a local step before merging changes to prompts, chunking, embeddings or retrieval.

## Limitations

- The corpus is synthetic and small (10 documents, about 20 chunks with the evaluation chunk sizes, 73 questions). It measures behaviour on clean, well-structured English text; scanned PDFs, tables with merged cells and other languages are not covered.
- The runner pins its own chunk sizes (target 600, max 800, min 300, overlap 100 characters) instead of the production ones (2000/2400/1000/200). With the production sizes each short document would be a single chunk and Recall@k would measure documents rather than passages. Baselines are tied to these values.
- In `--retrieval-only` mode follow-ups are searched with the raw follow-up question, so rewrite quality is not measured there.
- The LLM judge is a 7B model; its verdicts are noisy. Undecided verdicts never count as passes and are reported; single-item answer differences should not be over-read.
- Answer latency on CPU includes model loading and is not comparable between machines.

## Baseline run environment

The baseline was recorded in the Manus sandbox: 6 vCPUs of an ARM Neoverse-N1 server, 23 GB RAM, no GPU, Ollama 0.40.25, PostgreSQL 16.16 with pgvector 0.6.0, the evaluation chunk sizes above. Absolute latency is not comparable with other machines; retrieval metrics and rates should be close on any machine with the same models. On a GPU, the full run takes a few minutes.

CI uses `pgvector/pgvector:0.8.1-pg16` and `ollama/ollama:0.40.25` (the same Ollama version as the baseline).
