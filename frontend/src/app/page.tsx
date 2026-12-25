"use client";

import { useCallback, useEffect, useState } from "react";
import ApiTokenField from "@/components/ApiTokenField";
import ChatSection from "@/components/ChatSection";
import DocumentsSection from "@/components/DocumentsSection";
import SearchSection from "@/components/SearchSection";
import {
  fetchDatabaseStatus,
  fetchEmbeddingStatus,
  fetchHealth,
  fetchPrivacyStatus,
  type DatabaseStatus,
  type EmbeddingStatus,
  type HealthStatus,
  type PrivacyStatus,
} from "@/lib/api";
import { API_BASE_URL } from "@/lib/apiClient";

type ViewState<T> =
  | { state: "loading" }
  | { state: "ok"; value: T }
  | { state: "error"; message: string };

export default function HomePage() {
  const [health, setHealth] = useState<ViewState<HealthStatus>>({ state: "loading" });
  const [database, setDatabase] = useState<ViewState<DatabaseStatus>>({
    state: "loading",
  });
  const [embedding, setEmbedding] = useState<ViewState<EmbeddingStatus>>({
    state: "loading",
  });
  const [privacy, setPrivacy] = useState<ViewState<PrivacyStatus>>({
    state: "loading",
  });

  const load = useCallback(async () => {
    setHealth({ state: "loading" });
    setDatabase({ state: "loading" });
    setEmbedding({ state: "loading" });
    setPrivacy({ state: "loading" });

    const healthResult = await fetchHealth();
    setHealth(
      healthResult.ok
        ? { state: "ok", value: healthResult.data }
        : { state: "error", message: healthResult.error },
    );

    const databaseResult = await fetchDatabaseStatus();
    setDatabase(
      databaseResult.ok
        ? { state: "ok", value: databaseResult.data }
        : { state: "error", message: databaseResult.error },
    );

    const embeddingResult = await fetchEmbeddingStatus();
    setEmbedding(
      embeddingResult.ok
        ? { state: "ok", value: embeddingResult.data }
        : { state: "error", message: embeddingResult.error },
    );

    const privacyResult = await fetchPrivacyStatus();
    setPrivacy(
      privacyResult.ok
        ? { state: "ok", value: privacyResult.data }
        : { state: "error", message: privacyResult.error },
    );
  }, []);

  useEffect(() => {
    const timeoutId = window.setTimeout(() => {
      void load();
    }, 0);

    return () => window.clearTimeout(timeoutId);
  }, [load]);

  return (
    <main className="page">
      <header className="header">
        <h1>Private Document RAG System</h1>
        <p className="lede">
          A private, self-hosted platform for document ingestion and retrieval.
          Search your own files by meaning and exact words.
        </p>
        <ApiTokenField />
      </header>

      <section className="grid">
        <article className="card">
          <h2>Backend API</h2>
          <p className="endpoint">{API_BASE_URL}/health</p>
          {health.state === "loading" && <p className="muted">Checking&hellip;</p>}
          {health.state === "error" && (
            <p className="bad">Unreachable &mdash; {health.message}</p>
          )}
          {health.state === "ok" && (
            <>
              <p className="good">{health.value.status}</p>
              <p className="muted">Service: {health.value.service}</p>
              <p className="muted">Reported at: {health.value.timestampUtc}</p>
            </>
          )}
        </article>

        <article className="card">
          <h2>Database</h2>
          <p className="endpoint">{API_BASE_URL}/api/system/database-status</p>
          {database.state === "loading" && <p className="muted">Checking&hellip;</p>}
          {database.state === "error" && (
            <p className="bad">Unreachable &mdash; {database.message}</p>
          )}
          {database.state === "ok" && (
            <>
              <p className={database.value.isConnected ? "good" : "bad"}>
                {database.value.isConnected ? "Connected" : "Not connected"}
              </p>
              <p className="muted">Provider: {database.value.provider}</p>
              <p className="muted">Database: {database.value.database}</p>
              {database.value.message && (
                <p className="muted">{database.value.message}</p>
              )}
            </>
          )}
        </article>

        <article className="card">
          <h2>Embeddings</h2>
          <p className="endpoint">{API_BASE_URL}/api/system/embedding-status</p>
          {embedding.state === "loading" && <p className="muted">Checking&hellip;</p>}
          {embedding.state === "error" && (
            <p className="bad">Unreachable &mdash; {embedding.message}</p>
          )}
          {embedding.state === "ok" &&
            (embedding.value.enabled ? (
              <>
                <p className={embedding.value.reachable ? "good" : "bad"}>
                  {embedding.value.reachable ? "Provider reachable" : "Provider not reachable"}
                </p>
                <p className="muted">Provider: {embedding.value.provider}</p>
                <p className="muted">
                  Model: {embedding.value.model} ({embedding.value.dimensions} dimensions)
                </p>
                {embedding.value.message && <p className="bad">{embedding.value.message}</p>}
              </>
            ) : (
              <>
                <p className="muted">Disabled</p>
                <p className="muted">
                  Documents finish at Ready without vectors. Set Embedding:Enabled=true and start
                  Ollama to embed (see docs/setup.md).
                </p>
              </>
            ))}
        </article>
        <article className="card">
          <h2>Privacy</h2>
          <p className="endpoint">{API_BASE_URL}/api/system/privacy-status</p>
          {privacy.state === "loading" && <p className="muted">Checking&hellip;</p>}
          {privacy.state === "error" && (
            <p className="bad">Unreachable &mdash; {privacy.message}</p>
          )}
          {privacy.state === "ok" && (
            <>
              <p className={privacy.value.localOnly ? "good" : "bad"}>
                {privacy.value.localOnly
                  ? "LocalOnly: nothing is sent off this machine"
                  : "AllowCloud: cloud services may be used with per-document consent"}
              </p>
              <p className="muted">
                Embeddings: {privacy.value.embeddingProvider} / {privacy.value.embeddingModel}{" "}
                ({privacy.value.embeddingEndpointLocal ? "local endpoint" : "remote endpoint"})
              </p>
              <p className="muted">
                Answers: {privacy.value.chatModel}{" "}
                ({privacy.value.chatEndpointLocal ? "local endpoint" : "remote endpoint"})
              </p>
              {privacy.value.documentsWithoutVectors > 0 && (
                <p className="muted">
                  {privacy.value.documentsWithoutVectors} document(s) have no vectors and are
                  found by keywords only.
                </p>
              )}
              {privacy.value.message && <p className="bad">{privacy.value.message}</p>}
            </>
          )}
        </article>
      </section>

      <button type="button" className="refresh" onClick={() => void load()}>
        Refresh status
      </button>

      <ChatSection />

      <SearchSection />

      <DocumentsSection />

      <footer className="footer">
        <p className="muted">
          Vault ingests .txt, .md, .pdf, .docx and image files, extracts text per
          page (scans through local OCR, Word files with their headings and
          tables), chunks documents and (when enabled) embeds every chunk with a
          local model into pgvector. Search combines meaning and exact words; Chat answers from those
          passages with a local model, follows up on earlier turns and cites
          them, and conversations are stored only in your local database.
          Authentication is planned for a later phase.
        </p>
      </footer>
    </main>
  );
}
