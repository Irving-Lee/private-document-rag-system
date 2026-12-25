import { API_BASE_URL, ApiError, authHeaders, request } from "./apiClient";
import type { AnswerConfidence, AnswerSource } from "./ask";

export type ConversationSummary = {
  id: string;
  title: string;
  createdAt: string;
  updatedAt: string;
  messageCount: number;
};

export type ConversationMessage = {
  id: string;
  role: "user" | "assistant";
  content: string;
  searchQuery: string | null;
  found: boolean;
  model: string | null;
  tookMs: number | null;
  createdAt: string;
  sources: AnswerSource[];
  /** Live answers only: the model ran on a loopback endpoint (ADR-0015). */
  processedLocally?: boolean;
  confidence?: AnswerConfidence;
  advice?: string | null;
};

export type Conversation = {
  id: string;
  title: string;
  createdAt: string;
  updatedAt: string;
  messages: ConversationMessage[];
};

export type ConversationAnswer = {
  conversationId: string;
  title: string;
  notice: string | null;
  question: ConversationMessage;
  answer: ConversationMessage;
  processedLocally: boolean;
  /** Live answers only: confidence from the best passage similarity (ADR-0016). */
  confidence: AnswerConfidence;
};

export type ChatTurnRequest = {
  question: string;
  top?: number;
  docTypes?: string[];
  tags?: string[];
  documentDateFrom?: string;
  documentDateTo?: string;
};

export function listConversations() {
  return request<ConversationSummary[]>("/api/conversations");
}

export function getConversation(id: string) {
  return request<Conversation>(`/api/conversations/${id}`);
}

export async function createConversation(): Promise<ConversationSummary> {
  const response = await fetch(`${API_BASE_URL}/api/conversations`, { method: "POST", cache: "no-store", headers: authHeaders() }).catch(() => {
    throw new ApiError(0, "Backend unreachable. Is the API running on port 5000?");
  });
  if (!response.ok) {
    throw new ApiError(response.status, `Could not start a conversation (HTTP ${response.status}).`);
  }
  return (await response.json()) as ConversationSummary;
}

export async function deleteConversation(id: string): Promise<void> {
  const response = await fetch(`${API_BASE_URL}/api/conversations/${id}`, { method: "DELETE", cache: "no-store", headers: authHeaders() }).catch(() => {
    throw new ApiError(0, "Backend unreachable. Is the API running on port 5000?");
  });
  if (!response.ok && response.status !== 404) {
    throw new ApiError(response.status, `Could not delete the conversation (HTTP ${response.status}).`);
  }
}

async function problemMessage(response: Response): Promise<string> {
  try {
    const body = (await response.json()) as Record<string, unknown>;
    return typeof body.detail === "string" && body.detail ? body.detail : `Request failed with status ${response.status}`;
  } catch {
    return `Request failed with status ${response.status}`;
  }
}

type SseHandlers = {
  onMeta: (meta: { searchQuery: string; rewritten: boolean; fallback: boolean }) => void;
  onDelta: (text: string) => void;
  onDone: (answer: ConversationAnswer) => void;
  onError: (message: string) => void;
};

/**
 * POST /api/conversations/{id}/stream: `meta` (the query search used), `delta` pieces, then
 * `done` or `error`. 400/404/409/503 before the stream keep their status (ProblemDetails).
 */
export async function streamTurn(conversationId: string, body: ChatTurnRequest, handlers: SseHandlers, signal?: AbortSignal): Promise<void> {
  let response: Response;
  try {
    response = await fetch(`${API_BASE_URL}/api/conversations/${conversationId}/stream`, {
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
      while (!finished && (boundary = buffer.indexOf("\n\n")) >= 0) {
        const block = buffer.slice(0, boundary);
        buffer = buffer.slice(boundary + 2);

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
          continue;
        }

        let payload: Record<string, unknown>;
        try {
          payload = JSON.parse(data.join("\n")) as Record<string, unknown>;
        } catch {
          handlers.onError("The server sent an unreadable answer.");
          finished = true;
          continue;
        }

        if (name === "meta") {
          handlers.onMeta(payload as unknown as { searchQuery: string; rewritten: boolean; fallback: boolean });
        } else if (name === "delta" && typeof payload.text === "string") {
          handlers.onDelta(payload.text);
        } else if (name === "done") {
          handlers.onDone(payload as unknown as ConversationAnswer);
          finished = true;
        } else if (name === "error") {
          handlers.onError(typeof payload.detail === "string" ? payload.detail : "The answer failed.");
          finished = true;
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
