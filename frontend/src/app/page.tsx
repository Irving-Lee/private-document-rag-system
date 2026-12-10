"use client";

import { useCallback, useEffect, useState } from "react";
import DocumentsSection from "@/components/DocumentsSection";
import {
  API_BASE_URL,
  fetchDatabaseStatus,
  fetchHealth,
  type DatabaseStatus,
  type HealthStatus,
} from "@/lib/api";

type ViewState<T> =
  | { state: "loading" }
  | { state: "ok"; value: T }
  | { state: "error"; message: string };

export default function HomePage() {
  const [health, setHealth] = useState<ViewState<HealthStatus>>({ state: "loading" });
  const [database, setDatabase] = useState<ViewState<DatabaseStatus>>({
    state: "loading",
  });

  const load = useCallback(async () => {
    setHealth({ state: "loading" });
    setDatabase({ state: "loading" });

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
          A private, self-hosted platform for document ingestion, retrieval, and
          grounded question answering.
        </p>
      </header>

      <section className="grid">
        <article className="card">
          <h2>Backend API</h2>
          <p className="endpoint">{API_BASE_URL}/health</p>
          {health.state === "loading" && <p className="muted">Checkingâ€¦</p>}
          {health.state === "error" && (
            <p className="bad">Unreachable â€” {health.message}</p>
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
          {database.state === "loading" && <p className="muted">Checkingâ€¦</p>}
          {database.state === "error" && (
            <p className="bad">Unreachable â€” {database.message}</p>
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
      </section>

      <button type="button" className="refresh" onClick={() => void load()}>
        Refresh status
      </button>

      <DocumentsSection />

      <footer className="footer">
        <p className="muted">
          Phase 0 provides the project foundation, health checks, and database
          connectivity only. Document upload, parsing, chunking, embeddings,
          vector search, citations, authentication, and audit logging are planned
          for later phases.
        </p>
      </footer>
    </main>
  );
}

