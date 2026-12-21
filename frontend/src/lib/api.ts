import { requestResult } from "./apiClient";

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

export type EmbeddingStatus = {
  enabled: boolean;
  provider: string;
  model: string;
  dimensions: number;
  batchSize: number;
  reachable: boolean | null;
  message: string | null;
};

export function fetchHealth() {
  return requestResult<HealthStatus>("/health");
}

export function fetchDatabaseStatus() {
  return requestResult<DatabaseStatus>("/api/system/database-status");
}

export function fetchEmbeddingStatus() {
  return requestResult<EmbeddingStatus>("/api/system/embedding-status");
}
