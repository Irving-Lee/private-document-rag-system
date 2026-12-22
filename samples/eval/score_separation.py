#!/usr/bin/env python3
"""Evidence-threshold analysis for the golden set (ADR-0012, D6).

Compares the top bge-m3 cosine similarity of answerable / follow-up questions (against their expected
document's chunks) with the top similarity of unanswerable questions (against any chunk). Run it after
an evaluation run has ingested the corpus into the evaluation database:

    python3 samples/eval/score_separation.py --connection "Host=localhost;Port=5433;Database=private_rag_eval;Username=appuser;Password=apppassword"

Needs `psql` and a running Ollama with bge-m3. Read-only.
"""

import argparse
import json
import subprocess
import sys
import urllib.request
from pathlib import Path

import numpy as np


def to_conninfo(value: str) -> str:
    keys = {"host": "host", "port": "port", "database": "dbname", "username": "user", "password": "password"}
    parts = []
    for pair in value.split(";"):
        if "=" in pair:
            key, val = pair.split("=", 1)
            parts.append(f"{keys.get(key.strip().lower(), key.strip().lower())}='{val.strip()}'")
    return " ".join(parts)


def embed(endpoint: str, model: str, text: str) -> np.ndarray:
    request = urllib.request.Request(
        f"{endpoint}/api/embeddings",
        json.dumps({"model": model, "prompt": text}).encode(),
        {"Content-Type": "application/json"},
    )
    vector = np.array(json.load(urllib.request.urlopen(request, timeout=300))["embedding"], dtype=float)
    return vector / np.linalg.norm(vector)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--connection", required=True)
    parser.add_argument("--golden", default=str(Path(__file__).with_name("golden.json")))
    parser.add_argument("--ollama", default="http://localhost:11434")
    parser.add_argument("--embedding-model", default="bge-m3")
    args = parser.parse_args()

    def psql(sql: str) -> str:
        result = subprocess.run(["psql", to_conninfo(args.connection), "-Atq", "-c", sql],
                                capture_output=True, text=True, check=True)
        return result.stdout.strip()

    rows = [line.split("|") for line in psql(
        "select d.original_file_name, e.embedding::text from chunk_embeddings e "
        "join document_chunks c on c.id = e.chunk_id join documents d on d.id = c.document_id").splitlines()]
    if not rows:
        print("no chunks in the evaluation database; run the evaluation runner first", file=sys.stderr)
        return 2

    matrix = np.array([[float(x) for x in row[1].strip("[]").split(",")] for row in rows])
    matrix /= np.linalg.norm(matrix, axis=1, keepdims=True)
    golden = json.load(open(args.golden, encoding="utf-8"))

    answerable, unanswerable = [], []
    for item in golden["items"]:
        similarity = matrix @ embed(args.ollama, args.embedding_model, item["question"])
        expected = (item.get("expected") or {}).get("document")
        if item["type"] == "unanswerable":
            unanswerable.append(float(similarity.max()))
        elif expected:
            answerable.append(float(max(similarity[i] for i, row in enumerate(rows) if row[0] == expected)))

    def stats(values):
        values = sorted(values)
        return f"n={len(values)} min={values[0]:.4f} median={values[len(values) // 2]:.4f} max={values[-1]:.4f}"

    print(f"chunks: {len(rows)}")
    print("answerable/follow-up, expected document:", stats(answerable))
    print("unanswerable, any chunk:", stats(unanswerable))
    for threshold in (0.50, 0.55, 0.60):
        lost = sum(1 for v in answerable if v < threshold)
        passed = sum(1 for v in unanswerable if v >= threshold)
        print(f"threshold {threshold:.2f}: {lost} answerable below, {passed} unanswerable at or above")
    return 0


if __name__ == "__main__":
    sys.exit(main())
