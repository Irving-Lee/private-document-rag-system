export const API_BASE_URL = (
  process.env.NEXT_PUBLIC_API_BASE_URL || "http://localhost:5000"
).replace(/\/$/, "");

const API_TOKEN_KEY = "vault-api-token";

/** Phase 13 (ADR-0017): the local API token, kept only in this browser. */
export function getApiToken(): string {
  if (typeof window === "undefined") {
    return "";
  }

  return window.localStorage.getItem(API_TOKEN_KEY) ?? "";
}

/** Saves (or, for an empty value, removes) the token and returns the stored value. */
export function setApiToken(token: string): string {
  const trimmed = token.trim();
  if (typeof window !== "undefined") {
    if (trimmed) {
      window.localStorage.setItem(API_TOKEN_KEY, trimmed);
    } else {
      window.localStorage.removeItem(API_TOKEN_KEY);
    }
  }

  return trimmed;
}

/** `Authorization` header for the stored token, or nothing when none is set. */
export function authHeaders(): Record<string, string> {
  const token = getApiToken();
  return token ? { Authorization: `Bearer ${token}` } : {};
}

/** Error raised for non-2xx responses; message comes from the ProblemDetails body. */
export class ApiError extends Error {
  readonly status: number;

  constructor(status: number, message: string) {
    super(message);
    this.name = "ApiError";
    this.status = status;
  }
}

async function readErrorMessage(response: Response): Promise<string> {
  const fallback = `Request failed with status ${response.status}`;

  try {
    const contentType = response.headers.get("content-type") ?? "";

    if (!contentType.includes("application/json")) {
      const text = await response.text();
      return text || fallback;
    }

    const body = (await response.json()) as Record<string, unknown>;
    for (const key of ["detail", "error", "message", "title"]) {
      const value = body?.[key];
      if (typeof value === "string" && value.length > 0) {
        return value;
      }
    }

    return fallback;
  } catch {
    return fallback;
  }
}

export async function request<T>(path: string, init?: RequestInit): Promise<T> {
  let response: Response;

  try {
    response = await fetch(`${API_BASE_URL}${path}`, {
      cache: "no-store",
      ...init,
      headers: { ...authHeaders(), ...((init?.headers as Record<string, string> | undefined) ?? {}) },
    });
  } catch {
    throw new ApiError(0, "Backend unreachable. Is the API running on port 5000?");
  }

  if (!response.ok) {
    throw new ApiError(response.status, await readErrorMessage(response));
  }

  if (response.status === 204) {
    return undefined as T;
  }

  return (await response.json()) as T;
}

/** Like request(), but returns a result object instead of throwing. */
export async function requestResult<T>(
  path: string,
  init?: RequestInit,
): Promise<{ ok: true; data: T } | { ok: false; error: string }> {
  try {
    return { ok: true, data: await request<T>(path, init) };
  } catch (error) {
    return {
      ok: false,
      error: error instanceof Error ? error.message : "Request failed",
    };
  }
}
