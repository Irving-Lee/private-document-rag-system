"use client";

import { FormEvent, useEffect, useMemo, useRef, useState } from "react";
import { DOCUMENT_TYPES } from "@/lib/documents";
import {
  extractTerms,
  FALLBACK_SEARCH_CONFIG,
  formatScore,
  getSearchConfig,
  searchDocuments,
  splitByTerms,
  type SearchConfig,
  type SearchRequest,
  type SearchResponse,
  type SearchResultItem,
} from "@/lib/search";

const TOP_OPTIONS = [5, 10, 20, 50];

type SearchState =
  | { state: "idle" }
  | { state: "loading" }
  | { state: "ok"; response: SearchResponse; terms: string[] }
  | { state: "error"; message: string };

function errorMessage(error: unknown, fallback: string): string {
  return error instanceof Error ? error.message : fallback;
}

function Highlighted({ text, terms }: { text: string; terms: string[] }) {
  return (
    <>
      {splitByTerms(text, terms).map((part, index) =>
        part.hit ? (
          <mark key={index} className="search-mark">
            {part.text}
          </mark>
        ) : (
          <span key={index}>{part.text}</span>
        ),
      )}
    </>
  );
}

function MatchBadge({ result }: { result: SearchResultItem }) {
  const label =
    result.matchMode === "both" ? "Meaning + words" : result.matchMode === "vector" ? "Meaning" : "Words";
  const details = [
    result.vectorRank !== null ? `meaning rank ${result.vectorRank}` : null,
    result.vectorDistance !== null ? `distance ${result.vectorDistance.toFixed(3)}` : null,
    result.keywordRank !== null ? `word rank ${result.keywordRank}` : null,
    result.keywordScore !== null ? `text score ${result.keywordScore.toFixed(3)}` : null,
  ]
    .filter(Boolean)
    .join(" · ");

  return (
    <span className={`match-badge match-${result.matchMode}`} title={details || undefined}>
      {label}
    </span>
  );
}

export default function SearchSection() {
  const [config, setConfig] = useState<SearchConfig>(FALLBACK_SEARCH_CONFIG);
  const [query, setQuery] = useState("");
  const [docType, setDocType] = useState("");
  const [tags, setTags] = useState("");
  const [dateFrom, setDateFrom] = useState("");
  const [dateTo, setDateTo] = useState("");
  const [top, setTop] = useState<number>(FALLBACK_SEARCH_CONFIG.defaultTop);
  const [search, setSearch] = useState<SearchState>({ state: "idle" });
  const [expanded, setExpanded] = useState<Set<string>>(new Set());
  const abortRef = useRef<AbortController | null>(null);

  useEffect(() => {
    void getSearchConfig()
      .then((loaded) => {
        setConfig(loaded);
        setTop(loaded.defaultTop);
      })
      .catch(() => setConfig(FALLBACK_SEARCH_CONFIG));

    return () => abortRef.current?.abort();
  }, []);

  const topOptions = useMemo(
    () => Array.from(new Set([...TOP_OPTIONS, config.defaultTop])).filter((value) => value <= config.maxTop),
    [config.defaultTop, config.maxTop],
  );

  async function handleSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();

    const trimmed = query.trim();
    if (trimmed.length === 0) {
      setSearch({ state: "error", message: "Enter a word or question to search for." });
      return;
    }

    if (trimmed.length > config.maxQueryLength) {
      setSearch({
        state: "error",
        message: `The search is too long. Maximum length is ${config.maxQueryLength} characters.`,
      });
      return;
    }

    const request: SearchRequest = { query: trimmed, top };
    if (docType) {
      request.docTypes = [docType];
    }

    const tagList = tags
      .split(",")
      .map((tag) => tag.trim())
      .filter((tag) => tag.length > 0);
    if (tagList.length > 0) {
      request.tags = tagList;
    }

    if (dateFrom) {
      request.documentDateFrom = dateFrom;
    }

    if (dateTo) {
      request.documentDateTo = dateTo;
    }

    abortRef.current?.abort();
    const controller = new AbortController();
    abortRef.current = controller;

    setSearch({ state: "loading" });
    try {
      const response = await searchDocuments(request, controller.signal);
      setSearch({ state: "ok", response, terms: extractTerms(trimmed) });
    } catch (error) {
      if (controller.signal.aborted) {
        return;
      }

      setSearch({ state: "error", message: errorMessage(error, "The search failed.") });
    }
  }

  function handleClear() {
    abortRef.current?.abort();
    setQuery("");
    setDocType("");
    setTags("");
    setDateFrom("");
    setDateTo("");
    setTop(config.defaultTop);
    setExpanded(new Set());
    setSearch({ state: "idle" });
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

  return (
    <section className="search-section" aria-labelledby="search-heading">
      <div className="section-heading">
        <div>
          <h2 id="search-heading">Search your documents</h2>
          <p className="muted">
            Combines meaning (a vector match with {config.semanticSearchEnabled ? config.embeddingModel : "the local model"})
            and exact words (full-text search). Only documents that finished processing are searched.
          </p>
        </div>
      </div>

      <article className="card">
        <form role="search" onSubmit={(event) => void handleSubmit(event)} className="search-form">
          <label className="field search-query-field">
            <span className="field-label">Search</span>
            <input
              type="search"
              value={query}
              maxLength={config.maxQueryLength}
              placeholder="e.g. can I sublet the flat, or: deposit 500 euro"
              onChange={(event) => setQuery(event.target.value)}
              disabled={search.state === "loading"}
            />
          </label>

          <div className="search-filters">
            <label className="field">
              <span className="field-label">Document type</span>
              <select value={docType} onChange={(event) => setDocType(event.target.value)}>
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
              />
            </label>

            <label className="field">
              <span className="field-label">Document date from</span>
              <input type="date" value={dateFrom} onChange={(event) => setDateFrom(event.target.value)} />
            </label>

            <label className="field">
              <span className="field-label">Document date to</span>
              <input type="date" value={dateTo} onChange={(event) => setDateTo(event.target.value)} />
            </label>

            <label className="field">
              <span className="field-label">Results</span>
              <select value={top} onChange={(event) => setTop(Number(event.target.value))}>
                {topOptions.map((value) => (
                  <option key={value} value={value}>
                    {value}
                  </option>
                ))}
              </select>
            </label>
          </div>

          <div className="search-actions">
            <button type="submit" className="primary" disabled={search.state === "loading"}>
              {search.state === "loading" ? "Searching..." : "Search"}
            </button>
            <button type="button" className="refresh" onClick={handleClear}>
              Clear
            </button>
          </div>
        </form>

        {search.state === "error" && (
          <p className="bad document-message" role="alert">
            {search.message}
          </p>
        )}

        {search.state === "ok" && (
          <div className="search-results" aria-live="polite">
            {search.response.notice && (
              <p className="search-notice" role="status">
                {search.response.notice}
              </p>
            )}

            <p className="muted">
              {search.response.mode === "hybrid" ? "Meaning + words" : "Words only"} &middot;{" "}
              {search.response.results.length} result{search.response.results.length === 1 ? "" : "s"} &middot;{" "}
              {search.response.tookMs} ms
            </p>

            {search.response.results.length === 0 ? (
              <p className="muted">
                No results. Try other words, remove filters, or make sure the document finished processing (Ready).
              </p>
            ) : (
              <ol className="search-result-list">
                {search.response.results.map((result, index) => {
                  const isExpanded = expanded.has(result.chunkId);
                  const pages =
                    result.pageStart === result.pageEnd ? `p. ${result.pageStart}` : `pp. ${result.pageStart}–${result.pageEnd}`;

                  return (
                    <li key={result.chunkId} className="search-result">
                      <div className="search-result-header">
                        <span className="search-result-rank">{index + 1}</span>
                        <div>
                          <div className="search-result-title">{result.documentName}</div>
                          <div className="search-result-meta">
                            <span>{result.docType}</span>
                            <span>{pages}</span>
                            {result.documentDate && <span>{result.documentDate}</span>}
                            {result.sectionPath && <span className="search-result-section">{result.sectionPath}</span>}
                          </div>
                        </div>
                        <div className="search-result-badges">
                          <MatchBadge result={result} />
                          <span className="score-badge" title="Reciprocal rank fusion score">
                            {formatScore(result.score)}
                          </span>
                        </div>
                      </div>

                      {result.tags.length > 0 && (
                        <div className="tag-list">
                          {result.tags.map((tag) => (
                            <span key={tag} className="tag">
                              {tag}
                            </span>
                          ))}
                        </div>
                      )}

                      {isExpanded ? (
                        <pre className="chunk-preview search-full-text">{result.text}</pre>
                      ) : (
                        <p className="search-snippet">
                          <Highlighted text={result.snippet} terms={search.terms} />
                        </p>
                      )}

                      <button type="button" className="link-button" onClick={() => toggleExpanded(result.chunkId)}>
                        {isExpanded ? "Hide full chunk" : "Show full chunk"}
                      </button>
                    </li>
                  );
                })}
              </ol>
            )}
          </div>
        )}
      </article>
    </section>
  );
}
