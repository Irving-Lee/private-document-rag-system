"use client";

import { FormEvent, useEffect, useRef, useState } from "react";
import { DOCUMENT_TYPES } from "@/lib/documents";
import { getLlmStatus, splitAnswer, streamAsk, type AnswerResponse, type AskRequest, type LlmStatus } from "@/lib/ask";

type AskState =
  | { state: "idle" }
  | { state: "streaming"; text: string }
  | { state: "ok"; response: AnswerResponse }
  | { state: "error"; message: string };

const MAX_QUESTION = 500;

function Citation({ number }: { number: number }) {
  return (
    <button
      type="button"
      className="citation"
      title={`Go to source ${number}`}
      onClick={() =>
        document.getElementById(`ask-source-${number}`)?.scrollIntoView({ behavior: "smooth", block: "center" })
      }
    >
      [{number}]
    </button>
  );
}

function AnswerText({ text }: { text: string }) {
  return (
    <p className="ask-answer">
      {splitAnswer(text).map((part, index) =>
        part.citation !== null ? <Citation key={index} number={part.citation} /> : <span key={index}>{part.text}</span>,
      )}
    </p>
  );
}

export default function AskSection() {
  const [llm, setLlm] = useState<LlmStatus | null>(null);
  const [question, setQuestion] = useState("");
  const [docType, setDocType] = useState("");
  const [tags, setTags] = useState("");
  const [ask, setAsk] = useState<AskState>({ state: "idle" });
  const [expanded, setExpanded] = useState<Set<string>>(new Set());
  const abortRef = useRef<AbortController | null>(null);

  useEffect(() => {
    void getLlmStatus()
      .then(setLlm)
      .catch(() => setLlm(null));

    return () => abortRef.current?.abort();
  }, []);

  const busy = ask.state === "streaming";

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const trimmed = question.trim();
    if (trimmed.length === 0) {
      setAsk({ state: "error", message: "Enter a question about your documents." });
      return;
    }

    const body: AskRequest = { question: trimmed };
    if (docType) {
      body.docTypes = [docType];
    }
    const tagList = tags
      .split(",")
      .map((tag) => tag.trim())
      .filter((tag) => tag.length > 0);
    if (tagList.length > 0) {
      body.tags = tagList;
    }

    abortRef.current?.abort();
    const controller = new AbortController();
    abortRef.current = controller;

    let answer = "";
    setExpanded(new Set());
    setAsk({ state: "streaming", text: "" });

    try {
      await streamAsk(
        body,
        {
          onDelta: (text) => {
            answer += text;
            setAsk({ state: "streaming", text: answer });
          },
          onDone: (response) => setAsk({ state: "ok", response }),
          onError: (message) => setAsk({ state: "error", message }),
        },
        controller.signal,
      );
    } catch (error) {
      if (controller.signal.aborted) {
        setAsk({ state: "idle" });
        return;
      }
      setAsk({ state: "error", message: error instanceof Error ? error.message : "The answer failed." });
    }
  }

  function handleStop() {
    abortRef.current?.abort();
  }

  function toggleExpanded(chunkId: string) {
    setExpanded((current) => {
      const next = new Set(current);
      if (next.has(chunkId)) {
        next.delete(chunkId);
      } else {
        next.add(chunkId);
      }
      return next;
    });
  }

  const answerText = ask.state === "streaming" ? ask.text : ask.state === "ok" ? ask.response.answer : "";
  const response = ask.state === "ok" ? ask.response : null;

  return (
    <section className="search-section" aria-labelledby="ask-heading">
      <div className="section-heading">
        <div>
          <h2 id="ask-heading">Ask your documents</h2>
          <p className="muted">
            A local model ({llm?.model ?? "Ollama"}) answers from your own files and cites the exact passage. Nothing leaves
            your machine. If the documents do not contain the answer, it says so.
          </p>
        </div>
        {llm && (
          <p className={llm.enabled && llm.reachable ? "good ask-status" : "muted ask-status"}>
            {!llm.enabled
              ? "Answer generation is off (Chat:Enabled=false)."
              : llm.reachable
                ? "Local model ready"
                : "Ollama not reachable"}
          </p>
        )}
      </div>

      <article className="card">
        <form onSubmit={(event) => void handleSubmit(event)} className="search-form">
          <label className="field search-query-field">
            <span className="field-label">Question</span>
            <input
              type="text"
              value={question}
              maxLength={MAX_QUESTION}
              placeholder="e.g. What is the monthly rent and when is it due?"
              onChange={(event) => setQuestion(event.target.value)}
              disabled={busy}
            />
          </label>

          <div className="search-filters">
            <label className="field">
              <span className="field-label">Document type</span>
              <select value={docType} onChange={(event) => setDocType(event.target.value)} disabled={busy}>
                <option value="">Any type</option>
                {DOCUMENT_TYPES.map((type) => (
                  <option key={type} value={type}>
                    {type}
                  </option>
                ))}
              </select>
            </label>

            <label className="field">
              <span className="field-label">Tags (comma separated)</span>
              <input
                type="text"
                value={tags}
                placeholder="any of these tags"
                onChange={(event) => setTags(event.target.value)}
                disabled={busy}
              />
            </label>
          </div>

          <div className="search-actions">
            <button type="submit" className="primary" disabled={busy}>
              {busy ? "Answering..." : "Ask"}
            </button>
            {busy && (
              <button type="button" className="refresh" onClick={handleStop}>
                Stop
              </button>
            )}
          </div>
        </form>

        {ask.state === "error" && (
          <p className="bad document-message" role="alert">
            {ask.message}
          </p>
        )}

        {(ask.state === "streaming" || ask.state === "ok") && (
          <div className="ask-result" aria-live="polite">
            {ask.state === "streaming" && ask.text.length === 0 && (
              <p className="muted">Searching your documents and waiting for the model (the first answer can take a while)...</p>
            )}

            {answerText.length > 0 && (
              <AnswerText text={ask.state === "streaming" ? answerText : response!.answer} />
            )}

            {response && (
              <>
                {!response.found && response.notice && (
                  <p className="search-notice" role="status">
                    {response.notice}
                  </p>
                )}
                <p className="muted">
                  {response.sources.length} source{response.sources.length === 1 ? "" : "s"} &middot;{" "}
                  {response.searchMode === "hybrid" ? "Meaning + words" : "Words only"} &middot; {response.tookMs} ms &middot;{" "}
                  {response.model}
                </p>

                {response.sources.length > 0 && (
                  <ol className="search-result-list ask-sources">
                    {response.sources.map((source) => {
                      const isExpanded = expanded.has(source.chunkId);
                      const pages =
                        source.pageStart === source.pageEnd ? `p. ${source.pageStart}` : `pp. ${source.pageStart}–${source.pageEnd}`;

                      return (
                        <li key={source.chunkId} id={`ask-source-${source.number}`} className="search-result">
                          <div className="search-result-header">
                            <span className="search-result-rank">[{source.number}]</span>
                            <div>
                              <div className="search-result-title">{source.documentName}</div>
                              <div className="search-result-meta">
                                <span>{source.docType}</span>
                                <span>{pages}</span>
                                {source.sectionPath && <span className="search-result-section">{source.sectionPath}</span>}
                              </div>
                            </div>
                          </div>

                          {isExpanded ? (
                            <pre className="chunk-preview search-full-text">{source.text}</pre>
                          ) : (
                            <p className="search-snippet">{source.snippet}</p>
                          )}

                          <button type="button" className="link-button" onClick={() => toggleExpanded(source.chunkId)}>
                            {isExpanded ? "Hide full chunk" : "Show full chunk"}
                          </button>
                        </li>
                      );
                    })}
                  </ol>
                )}
              </>
            )}
          </div>
        )}
      </article>
    </section>
  );
}
