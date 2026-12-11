
export type DocumentStatus = "Uploaded" | "Processing" | "Processed" | "Failed";

export type DocumentSummary = {
  id: string;
  originalFileName: string;
  contentType: string;
  extension: string;
  fileSizeBytes: number;
  status: DocumentStatus;
  errorMessage: string | null;
  createdAtUtc: string;
  updatedAtUtc: string | null;
  processedAtUtc: string | null;
};

export type UploadDocumentResult = {
  id: string;
  originalFileName: string;
  status: DocumentStatus;
  errorMessage: string | null;
  createdAtUtc: string;
  processedAtUtc: string | null;
};

export type DocumentContent = {
  documentId: string;
  originalFileName: string;
  status: DocumentStatus;
  errorMessage: string | null;
  extractedText: string | null;
};

export type DocumentChunk = {
  id: string;
  documentId: string;
  chunkIndex: number;
  textContent: string;
  characterCount: number;
  startCharacterIndex: number;
  endCharacterIndex: number;
  createdAt: string;
};

export type RebuildDocumentChunksResult = {
  documentId: string;
  chunkCount: number;
  chunkSize: number;
  chunkOverlap: number;
};

const API_BASE_URL =
  process.env.NEXT_PUBLIC_API_BASE_URL?.replace(/\/$/, "") ||
  "http://localhost:5000";

async function readErrorMessage(response: Response): Promise<string> {
  const fallback = `Request failed with status ${response.status}`;

  try {
    const contentType = response.headers.get("content-type") || "";

    if (contentType.includes("application/json")) {
      const body = await response.json();

      if (typeof body === "string") {
        return body;
      }

      if (body?.message && typeof body.message === "string") {
        return body.message;
      }

      if (body?.error && typeof body.error === "string") {
        return body.error;
      }

      if (body?.title && typeof body.title === "string") {
        return body.title;
      }

      if (body?.detail && typeof body.detail === "string") {
        return body.detail;
      }

      return JSON.stringify(body);
    }

    const text = await response.text();
    return text || fallback;
  } catch {
    return fallback;
  }
}

export async function uploadDocument(
  file: File
): Promise<UploadDocumentResult> {
  const formData = new FormData();
  formData.append("file", file);

  const response = await fetch(`${API_BASE_URL}/api/documents/upload`, {
    method: "POST",
    body: formData,
  });

  if (!response.ok) {
    throw new Error(await readErrorMessage(response));
  }

  return response.json();
}

export async function getDocuments(): Promise<DocumentSummary[]> {
  const response = await fetch(`${API_BASE_URL}/api/documents`, {
    method: "GET",
    cache: "no-store",
  });

  if (!response.ok) {
    throw new Error(await readErrorMessage(response));
  }

  return response.json();
}

export async function getDocumentContent(
  documentId: string
): Promise<DocumentContent> {
  const response = await fetch(
    `${API_BASE_URL}/api/documents/${encodeURIComponent(documentId)}/content`,
    {
      method: "GET",
      cache: "no-store",
    }
  );

  if (!response.ok) {
    throw new Error(await readErrorMessage(response));
  }

  return response.json();
}

export async function deleteDocument(documentId: string): Promise<void> {
  const response = await fetch(
    `${API_BASE_URL}/api/documents/${encodeURIComponent(documentId)}`,
    {
      method: "DELETE",
    }
  );

  if (!response.ok) {
    throw new Error(await readErrorMessage(response));
  }
}


export async function getDocumentChunks(
  documentId: string
): Promise<DocumentChunk[]> {
  const response = await fetch(
    `${API_BASE_URL}/api/documents/${encodeURIComponent(documentId)}/chunks`,
    {
      method: "GET",
      cache: "no-store",
    }
  );

  if (!response.ok) {
    throw new Error(await readErrorMessage(response));
  }

  return response.json();
}

export async function rebuildDocumentChunks(
  documentId: string
): Promise<RebuildDocumentChunksResult> {
  const response = await fetch(
    `${API_BASE_URL}/api/documents/${encodeURIComponent(documentId)}/chunks/rebuild`,
    {
      method: "POST",
    }
  );

  if (!response.ok) {
    throw new Error(await readErrorMessage(response));
  }

  return response.json();
}
