export const API_BASE_URL =
  process.env.NEXT_PUBLIC_API_BASE_URL ?? "http://localhost:5000";

export type HealthStatus = {
  status: string;
  service: string;
  timestampUtc: string;
};

export type DatabaseStatus = {
  isConnected: boolean;
  provider: string;
  database: string;
  message: string | null;
};

export type ServiceResult<T> =
  | { ok: true; data: T }
  | { ok: false; error: string };

async function getJson<T>(path: string): Promise<ServiceResult<T>> {
  try {
    const response = await fetch(`${API_BASE_URL}${path}`, {
      cache: "no-store",
      headers: { Accept: "application/json" },
    });

    if (!response.ok) {
      return { ok: false, error: `HTTP ${response.status}` };
    }

    return { ok: true, data: (await response.json()) as T };
  } catch {
    return { ok: false, error: "Backend unreachable" };
  }
}

export function fetchHealth(): Promise<ServiceResult<HealthStatus>> {
  return getJson<HealthStatus>("/health");
}

export function fetchDatabaseStatus(): Promise<ServiceResult<DatabaseStatus>> {
  return getJson<DatabaseStatus>("/api/system/database-status");
}