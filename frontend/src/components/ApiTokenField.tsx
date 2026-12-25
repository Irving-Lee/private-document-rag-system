"use client";

import { useState } from "react";
import { getApiToken, setApiToken } from "@/lib/apiClient";

/**
 * Phase 13 (ADR-0017): the local API token. It is kept in this browser's localStorage only,
 * sent as `Authorization: Bearer` with every API request and never logged.
 */
export default function ApiTokenField() {
  const [value, setValue] = useState("");
  const [saved, setSaved] = useState(false);
  const [hasToken, setHasToken] = useState(() => getApiToken().length > 0);

  function save(event: React.FormEvent) {
    event.preventDefault();
    const stored = setApiToken(value);
    setHasToken(stored.length > 0);
    setValue("");
    setSaved(true);
    // Every section reads the token on its next request; reload for a clean state.
    window.setTimeout(() => window.location.reload(), 600);
  }

  return (
    <details className="api-token">
      <summary>
        API token: <span className={hasToken ? "good" : "muted"}>{hasToken ? "set" : "not set"}</span>
      </summary>
      <form onSubmit={save} className="api-token-form">
        <label htmlFor="api-token-input" className="muted">
          Needed only when the server sets <code>Auth:ApiToken</code>. Generate one with{" "}
          <code>openssl rand -base64 32</code>.
        </label>
        <input
          id="api-token-input"
          type="password"
          autoComplete="off"
          placeholder={hasToken ? "Replace the stored token (leave empty to remove)" : "Paste the token"}
          value={value}
          onChange={(event) => {
            setValue(event.target.value);
            setSaved(false);
          }}
        />
        <button type="submit" disabled={value.length === 0 && !hasToken}>
          Save
        </button>
        {saved && <span className="good">Saved in this browser.</span>}
      </form>
    </details>
  );
}
