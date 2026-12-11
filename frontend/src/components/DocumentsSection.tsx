"use client";

import { ChangeEvent, useEffect, useMemo, useState } from "react";
import {
  deleteDocument,
  DocumentChunk,
  DocumentContent,
  DocumentSummary,
  getDocumentChunks,
  getDocumentContent,
  getDocuments,
  rebuildDocumentChunks,
  uploadDocument,
} from "@/lib/documents";

const MAX_FILE_SIZE_BYTES = 10 * 1024 * 1024;
const ALLOWED_EXTENSIONS = [".txt", ".md", ".pdf"];

export default function DocumentsSection() {
  const [documents, setDocuments] = useState<DocumentSummary[]>([]);
  const [selectedFile, setSelectedFile] = useState<File | null>(null);
  const [selectedContent, setSelectedContent] =
    useState<DocumentContent | null>(null);

  const [selectedDocumentId, setSelectedDocumentId] = useState<string | null>(
    null,
  );

  const [selectedChunkDocumentId, setSelectedChunkDocumentId] = useState<
    string | null
  >(null);
  const [chunks, setChunks] = useState<DocumentChunk[]>([]);

  const [isLoadingDocuments, setIsLoadingDocuments] = useState(false);
  const [isUploading, setIsUploading] = useState(false);
  const [isLoadingContent, setIsLoadingContent] = useState(false);
  const [isLoadingChunks, setIsLoadingChunks] = useState(false);
  const [isRebuildingChunks, setIsRebuildingChunks] = useState(false);

  const [deletingDocumentId, setDeletingDocumentId] = useState<string | null>(
    null,
  );

  const [uploadMessage, setUploadMessage] = useState<string | null>(null);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [chunkMessage, setChunkMessage] = useState<string | null>(null);

  const selectedFileExtension = useMemo(() => {
    if (!selectedFile) {
      return "";
    }

    const lastDotIndex = selectedFile.name.lastIndexOf(".");
    return lastDotIndex >= 0
      ? selectedFile.name.slice(lastDotIndex).toLowerCase()
      : "";
  }, [selectedFile]);

  async function refreshDocuments() {
    setIsLoadingDocuments(true);
    setErrorMessage(null);

    try {
      const result = await getDocuments();
      setDocuments(result);
    } catch (error) {
      setErrorMessage(
        error instanceof Error
          ? error.message
          : "Failed to load uploaded documents.",
      );
    } finally {
      setIsLoadingDocuments(false);
    }
  }

  useEffect(() => {
    const timeoutId = window.setTimeout(() => {
      void refreshDocuments();
    }, 0);

    return () => window.clearTimeout(timeoutId);
  }, []);

  function handleFileChange(event: ChangeEvent<HTMLInputElement>) {
    setUploadMessage(null);
    setErrorMessage(null);

    const file = event.target.files?.[0] ?? null;
    setSelectedFile(file);

    if (!file) {
      return;
    }

    const extension =
      file.name.lastIndexOf(".") >= 0
        ? file.name.slice(file.name.lastIndexOf(".")).toLowerCase()
        : "";

    if (!ALLOWED_EXTENSIONS.includes(extension)) {
      setErrorMessage("Unsupported file type. Allowed file types: .txt, .md, .pdf.");
      return;
    }

    if (file.size === 0) {
      setErrorMessage("The selected file is empty. Please choose a non-empty file.");
      return;
    }

    if (file.size > MAX_FILE_SIZE_BYTES) {
      setErrorMessage("The selected file is too large. Maximum size is 10 MB.");
    }
  }

  async function handleUpload() {
    if (!selectedFile) {
      setErrorMessage("Select a file before uploading.");
      return;
    }

    if (!ALLOWED_EXTENSIONS.includes(selectedFileExtension)) {
      setErrorMessage("Unsupported file type. Allowed file types: .txt, .md, .pdf.");
      return;
    }

    if (selectedFile.size === 0) {
      setErrorMessage("The selected file is empty. Please choose a non-empty file.");
      return;
    }

    if (selectedFile.size > MAX_FILE_SIZE_BYTES) {
      setErrorMessage("The selected file is too large. Maximum size is 10 MB.");
      return;
    }

    setIsUploading(true);
    setUploadMessage(null);
    setErrorMessage(null);

    try {
      const result = await uploadDocument(selectedFile);
      setUploadMessage(
        `Uploaded "${result.originalFileName}" with status ${result.status}.`,
      );
      setSelectedFile(null);

      const fileInput = document.getElementById(
        "document-file-input",
      ) as HTMLInputElement | null;

      if (fileInput) {
        fileInput.value = "";
      }

      await refreshDocuments();
    } catch (error) {
      setErrorMessage(
        error instanceof Error ? error.message : "Failed to upload document.",
      );
    } finally {
      setIsUploading(false);
    }
  }

  async function handleViewText(document: DocumentSummary) {
    setSelectedDocumentId(document.id);
    setSelectedContent(null);
    setIsLoadingContent(true);
    setErrorMessage(null);

    try {
      const content = await getDocumentContent(document.id);
      setSelectedContent(content);
    } catch (error) {
      setErrorMessage(
        error instanceof Error
          ? error.message
          : "Failed to load extracted text.",
      );
    } finally {
      setIsLoadingContent(false);
    }
  }

  async function handleViewChunks(document: DocumentSummary) {
    setSelectedChunkDocumentId(document.id);
    setChunks([]);
    setChunkMessage(null);
    setErrorMessage(null);
    setIsLoadingChunks(true);

    try {
      const result = await getDocumentChunks(document.id);
      setChunks(result);
    } catch (error) {
      setErrorMessage(
        error instanceof Error ? error.message : "Failed to load document chunks.",
      );
    } finally {
      setIsLoadingChunks(false);
    }
  }

  async function handleRebuildChunks(document: DocumentSummary) {
  setSelectedChunkDocumentId(document.id);
  setChunks([]);
  setChunkMessage(null);
  setErrorMessage(null);
  setIsRebuildingChunks(true);

  try {
    const rebuildResult = await rebuildDocumentChunks(document.id);

    setChunkMessage(
      `Rebuilt ${rebuildResult.chunkCount} chunks using size ${rebuildResult.chunkSize} and overlap ${rebuildResult.chunkOverlap}.`,
    );

    const updatedChunks = await getDocumentChunks(document.id);
    setChunks(updatedChunks);
  } catch (error) {
    setErrorMessage(
      error instanceof Error
        ? error.message
        : "Failed to rebuild document chunks.",
    );
  } finally {
    setIsRebuildingChunks(false);
  }
}

  async function handleDelete(document: DocumentSummary) {
    const confirmed = window.confirm(
      `Delete "${document.originalFileName}"? This removes the database rows and stored file.`,
    );

    if (!confirmed) {
      return;
    }

    setDeletingDocumentId(document.id);
    setErrorMessage(null);
    setUploadMessage(null);

    try {
      await deleteDocument(document.id);

      if (selectedChunkDocumentId === document.id) {
        setSelectedChunkDocumentId(null);
        setChunks([]);
        setChunkMessage(null);
      }

      await refreshDocuments();
    } catch (error) {
      setErrorMessage(
        error instanceof Error ? error.message : "Failed to delete document.",
      );
    } finally {
      setDeletingDocumentId(null);
    }
  }

  function formatBytes(bytes: number) {
    if (bytes === 0) {
      return "0 B";
    }

    const units = ["B", "KB", "MB", "GB"];
    const index = Math.floor(Math.log(bytes) / Math.log(1024));
    const value = bytes / Math.pow(1024, index);

    return `${value.toFixed(index === 0 ? 0 : 1)} ${units[index]}`;
  }

  function formatDate(value: string | null) {
    if (!value) {
      return "-";
    }

    const date = new Date(value);

    if (Number.isNaN(date.getTime())) {
      return value;
    }

    return date.toLocaleString();
  }

  return (
    <section className="documents-section">
      <div className="section-heading">
        <div>
          <h2>Document ingestion</h2>
          <p className="muted">
            Upload .txt, .md, and text-based .pdf files for local document
            ingestion. This section does not use AI, embeddings, vector search,
            OCR, RAG chat, or MCP.
          </p>
        </div>

        <button
          type="button"
          className="refresh"
          onClick={() => void refreshDocuments()}
          disabled={isLoadingDocuments}
        >
          {isLoadingDocuments ? "Refreshing..." : "Refresh documents"}
        </button>
      </div>

      <article className="card document-upload-card">
        <h3>Upload document</h3>

        <label className="field-label" htmlFor="document-file-input">
          Select file
        </label>

        <input
          id="document-file-input"
          type="file"
          accept=".txt,.md,.pdf"
          onChange={handleFileChange}
          disabled={isUploading}
        />

        <p className="muted">Allowed file types: .txt, .md, .pdf</p>
        <p className="muted">Maximum file size: 10 MB</p>

        <button
          type="button"
          className="refresh"
          onClick={() => void handleUpload()}
          disabled={isUploading || !selectedFile}
        >
          {isUploading ? "Uploading..." : "Upload document"}
        </button>

        {uploadMessage && (
          <p className="good document-message" role="status">
            {uploadMessage}
          </p>
        )}

        {errorMessage && (
          <p className="bad document-message" role="alert">
            {errorMessage}
          </p>
        )}
      </article>

      <article className="card">
        <h3>Uploaded documents</h3>

        {isLoadingDocuments ? (
          <p className="muted">Loading documents...</p>
        ) : documents.length === 0 ? (
          <p className="muted">No documents uploaded yet.</p>
        ) : (
          <div className="documents-table-wrapper">
            <table className="documents-table">
              <thead>
                <tr>
                  <th>Original filename</th>
                  <th>Extension</th>
                  <th>Size</th>
                  <th>Status</th>
                  <th>Uploaded</th>
                  <th>Actions</th>
                </tr>
              </thead>
              <tbody>
                {documents.map((document) => (
                  <tr key={document.id}>
                    <td>{document.originalFileName}</td>
                    <td>{document.extension}</td>
                    <td>{formatBytes(document.fileSizeBytes)}</td>
                    <td>
                      <span
                        className={`status-badge status-${document.status.toLowerCase()}`}
                      >
                        {document.status}
                      </span>
                      {document.status === "Failed" && document.errorMessage && (
                        <p className="bad compact">{document.errorMessage}</p>
                      )}
                    </td>
                    <td>{formatDate(document.createdAtUtc)}</td>
                    <td>
                      <div className="document-actions">
                        <button
                          type="button"
                          className="refresh"
                          onClick={() => void handleViewText(document)}
                          disabled={isLoadingContent}
                        >
                          {isLoadingContent && selectedDocumentId === document.id
                            ? "Loading..."
                            : "View text"}
                        </button>

                        <button
                          type="button"
                          className="refresh"
                          onClick={() => void handleViewChunks(document)}
                          disabled={isLoadingChunks}
                        >
                          {isLoadingChunks && selectedChunkDocumentId === document.id
                            ? "Loading chunks..."
                            : "View chunks"}
                        </button>

                        <button
                          type="button"
                          className="refresh"
                          onClick={() => void handleRebuildChunks(document)}
                          disabled={isRebuildingChunks || document.status !== "Processed"}
                        >
                          {isRebuildingChunks && selectedChunkDocumentId === document.id
                            ? "Rebuilding..."
                            : "Rebuild chunks"}
                        </button>

                        <button
                          type="button"
                          className="danger"
                          onClick={() => void handleDelete(document)}
                          disabled={deletingDocumentId === document.id}
                        >
                          {deletingDocumentId === document.id
                            ? "Deleting..."
                            : "Delete"}
                        </button>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </article>

      <article className="card">
        <h3>Extracted text preview</h3>

        {!selectedDocumentId && (
          <p className="muted">Select “View text” for a document.</p>
        )}

        {isLoadingContent && <p className="muted">Loading extracted text...</p>}

        {selectedContent && !isLoadingContent && (
          <>
            <p className="muted">
              {selectedContent.originalFileName} — {selectedContent.status}
            </p>

            {selectedContent.status === "Failed" ? (
              <p className="bad">
                {selectedContent.errorMessage ||
                  "Document extraction failed. No extracted text is available."}
              </p>
            ) : selectedContent.extractedText ? (
              <pre className="text-preview">{selectedContent.extractedText}</pre>
            ) : (
              <p className="muted">No extracted text is available.</p>
            )}
          </>
        )}
      </article>
      <article className="card">
        <h3>Document chunks</h3>

        {!selectedChunkDocumentId && (
          <p className="muted">Select “View chunks” for a processed document.</p>
        )}

        {isLoadingChunks && <p className="muted">Loading document chunks...</p>}

        {chunkMessage && (
          <p className="good document-message" role="status">
            {chunkMessage}
          </p>
        )}

        {selectedChunkDocumentId &&
          !isLoadingChunks &&
          chunks.length === 0 && (
            <p className="muted">No chunks found for this document.</p>
          )}

        {chunks.length > 0 && (
          <div className="chunks-list">
            {chunks.map((chunk) => (
              <article key={chunk.id} className="chunk-card">
                <div className="chunk-meta">
                  <strong>Chunk {chunk.chunkIndex}</strong>
                  <span>
                    Characters {chunk.startCharacterIndex}-
                    {chunk.endCharacterIndex}
                  </span>
                  <span>{chunk.characterCount} characters</span>
                </div>

                <pre className="chunk-preview">{chunk.textContent}</pre>
              </article>
            ))}
          </div>
        )}
      </article>
    </section>
  );
}
