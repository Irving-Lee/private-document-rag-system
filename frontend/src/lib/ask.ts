import { API_BASE_URL, ApiError, authHeaders, request } from "./apiClient";
import type { SearchMode } from "./search";

export type AnswerSource = {
  number: number;
  chunkId: string;
  documentId: string;
  documentName: string;
  docType: string;
  pageStart: number;
  pageEnd: number;
  sectionPath: string | null;
  snippet: string;
  text: string;
};

/** Deterministic confidence from the best passage similarity (ADR-0016). */
export type AnswerConfidence = "high" | "medium" | "low" | "none";

export type AnswerResponse = {
  answer: string;
  found: boolean;
  notice: string | null;
  searchMode: SearchMode;
  model: string;
  tookMs: number;
  sources: AnswerSource[];
  /** The model ran on a loopback endpoint (ADR-0015). */
  processedLocally: boolean;
  /** Phase 12 (Vault §7.1 / §11). */
  confidence: AnswerConfidence;
  /** Phase 12 (Vault §7.2): server-added "not medical, tax or legal advice" note, or null. */
  advice: string | null;
};

export type AskRequest = {
  question: string;
  top?: number;
  docTypes?: string[];
  tags?: string[];
  documentDateFrom?: string;
  documentDateTo?: string;
};

export type LlmStatus = {
  enabled: boolean;
  model: string;
  endpoint: string;
  reachable: boolean | null;
};

export function getLlmStatus() {
  return request<LlmStatus>("/api/system/llm-status");
}

async function problemMessage(response: Response): Promise<string> {
  const fallback = `Request failed with status ${response.status}`;
  try {
    const text = await response.text();
    try {
      const body = JSON.parse(text) as Record<string, unknown>;
      return typeof body.detail === "string" && body.detail ? body.detail : fallback;
    } catch {
      return text || fallback;
    }
  } catch {
    return fallback;
  }
}

type StreamHandlers = {
  onDelta: (text: string) => void;
  onDone: (response: AnswerResponse) => void;
  onError: (message: string) => void;
};

/**
 * POST /api/ask/stream (server-sent events): `delta` pieces, then `done` with the answer and
 * verified sources, or `error`. Errors before streaming keep their HTTP status (400/503).
 * Aborting the signal stops silently.
 */
export async function streamAsk(body: AskRequest, handlers: StreamHandlers, signal?: AbortSignal): Promise<void> {
  let response: Response;
  try {
    response = await fetch(`${API_BASE_URL}/api/ask/stream`, {
      method: "POST",
      headers: { ...authHeaders(), "Content-Type": "application/json", Accept: "text/event-stream" },
      body: JSON.stringify(body),
      cache: "no-store",
      signal,
    });
  } catch {
    if (signal?.aborted) {
      return;
    }
    throw new ApiError(0, "Backend unreachable. Is the API running on port 5000?");
  }

  if (!response.ok || !response.body) {
    throw new ApiError(response.status, await problemMessage(response));
  }

  const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
  let buffer = "";
  let finished = false;

  try {
    while (!finished) {
      const { value, done } = await reader.read();
      if (done) {
        break;
      }

      buffer += value.replace(/\r\n/g, "\n");
      let boundary: number;
      while ((boundary = buffer.indexOf("\n\n")) >= 0) {
        const block = buffer.slice(0, boundary);
        buffer = buffer.slice(boundary + 2);
        const event = dispatchEventBlock(block, handlers);
        if (event === "done") {
          finished = true;
          break;
        }
      }
    }

    if (!finished && !signal?.aborted) {
      throw new ApiError(0, "The connection closed before the answer was complete.");
    }
  } finally {
    void reader.cancel().catch(() => undefined);
  }
}

function dispatchEventBlock(block: string, handlers: StreamHandlers): "delta" | "done" | "error" | null {
  let name = "message";
  const data: string[] = [];
  for (const line of block.split("\n")) {
    if (line.startsWith("event:")) {
      name = line.slice(6).trim();
    } else if (line.startsWith("data:")) {
      data.push(line.slice(5).trimStart());
    }
  }

  if (data.length === 0) {
    return null;
  }

  try {
    const payload = JSON.parse(data.join("\n")) as Record<string, unknown>;
    if (name === "delta" && typeof payload.text === "string") {
      handlers.onDelta(payload.text);
      return "delta";
    }
    if (name === "done") {
      handlers.onDone(payload as unknown as AnswerResponse);
      return "done";
    }
    if (name === "error") {
      handlers.onError(typeof payload.detail === "string" ? payload.detail : "The answer failed.");
      return "error";
    }
  } catch {
    handlers.onError("The server sent an unreadable answer.");
    return "error";
  }

  return null;
}

export type AnswerPart = { text: string; citation: number | null };

/** Splits an answer into plain text and [n] citation markers. */
export function splitAnswer(answer: string): AnswerPart[] {
  const parts: AnswerPart[] = [];
  const pattern = /\[(\d{1,3})\]/g;
  let last = 0;
  let match: RegExpExecArray | null;
  while ((match = pattern.exec(answer)) !== null) {
    if (match.index > last) {
      parts.push({ text: answer.slice(last, match.index), citation: null });
    }
    parts.push({ text: match[0], citation: Number(match[1]) });
    last = match.index + match[0].length;
  }
  if (last < answer.length) {
    parts.push({ text: answer.slice(last), citation: null });
  }
  return parts;
}
