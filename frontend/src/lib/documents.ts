import { request } from "./apiClient";

export const TRANSIENT_STATUSES = [
  "Uploaded",
  "Extracting",
  "Chunking",
  "Embedding",
] as const;

export type DocumentStatus =
  | (typeof TRANSIENT_STATUSES)[number]
  | "Ready"
  | "Failed"
  | "Quarantined"
  /** A newer upload with the same file name replaced this one (ADR-0018). */
  | "Superseded";

export const DOCUMENT_TYPES = [
  "Other",
  "Tax",
  "Medical",
  "Insurance",
  "Lease",
  "Contract",
  "Manual",
] as const;

export type DocumentSummary = {
  id: string;
  originalFileName: string;
  contentType: string;
  extension: string;
  fileSizeBytes: number;
  status: DocumentStatus;
  docType: string;
  tags: string[];
  documentDate: string | null;
  pageCount: number;
  errorMessage: string | null;
  quarantineReason: string | null;
  contentHash: string;
  createdAtUtc: string;
  updatedAtUtc: string | null;
  processedAtUtc: string | null;
  chunkCount: number;
  embeddedChunkCount: number;
  embeddingModel: string | null;
  /** Ingestion warning, e.g. low OCR confidence (ADR-0013). */
  warning: string | null;
  /** Upload consent to send this document to a cloud embedding provider (ADR-0015). */
  cloudAllowed: boolean;
  /** 1 for the first upload of this file name, +1 for each later one. */
  version: number;
  /** The document that replaced this one, or null while this version is current. */
  supersededById: string | null;
};

export type DocumentPage = {
  pageNumber: number;
  text: string;
  extractionMethod: string;
  ocrConfidence: number | null;
};

export type DocumentContent = {
  documentId: string;
  originalFileName: string;
  status: DocumentStatus;
  errorMessage: string | null;
  warning: string | null;
  pages: DocumentPage[];
};

export type DocumentChunk = {
  id: string;
  documentId: string;
  chunkIndex: number;
  textContent: string;
  characterCount: number;
  startOffset: number;
  endOffset: number;
  pageStart: number;
  pageEnd: number;
  sectionPath: string | null;
  tokenCount: number | null;
  createdAt: string;
  contextHeader: string | null;
  embeddedModels: string[];
};

export type PagedResult<T> = { items: T[]; total: number };

export type DocumentConfiguration = {
  allowedExtensions: string[];
  maxFileSizeBytes: number;
  maxFileNameLength: number;
  allowedDocumentTypes: string[];
};

export type UploadMetadata = {
  docType: string;
  tags: string;
  documentDate: string;
  cloudAllowed: boolean;
};

export function isTransient(status: DocumentStatus): boolean {
  return (TRANSIENT_STATUSES as readonly string[]).includes(status);
}

export function uploadDocument(file: File, metadata: UploadMetadata) {
  const form = new FormData();
  form.append("file", file);
  form.append("docType", metadata.docType);

  if (metadata.tags.trim().length > 0) {
    form.append("tags", metadata.tags);
  }

  if (metadata.documentDate) {
    form.append("documentDate", metadata.documentDate);
  }

  if (metadata.cloudAllowed) {
    form.append("cloudAllowed", "true");
  }

  return request<DocumentSummary>("/api/documents", { method: "POST", body: form });
}

export function getDocuments() {
  return request<DocumentSummary[]>("/api/documents");
}

export function getDocumentConfiguration() {
  return request<DocumentConfiguration>("/api/documents/config");
}

export function getDocumentContent(documentId: string) {
  return request<DocumentContent>(`/api/documents/${encodeURIComponent(documentId)}/content`);
}

export function getDocumentChunks(documentId: string, skip = 0, take = 100) {
  const query = new URLSearchParams({ skip: String(skip), take: String(take) });
  return request<PagedResult<DocumentChunk>>(
    `/api/documents/${encodeURIComponent(documentId)}/chunks?${query}`,
  );
}

export function reindexDocument(documentId: string) {
  return request<DocumentSummary>(`/api/documents/${encodeURIComponent(documentId)}/reindex`, {
    method: "POST",
  });
}

export function deleteDocument(documentId: string) {
  return request<void>(`/api/documents/${encodeURIComponent(documentId)}`, { method: "DELETE" });
}
