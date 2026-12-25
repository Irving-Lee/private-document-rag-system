"use client";

import { ChangeEvent, useCallback, useEffect, useMemo, useState } from "react";
import {
  deleteDocument,
  DOCUMENT_TYPES,
  DocumentChunk,
  DocumentContent,
  DocumentConfiguration,
  DocumentSummary,
  getDocumentChunks,
  getDocumentConfiguration,
  getDocumentContent,
  getDocuments,
  isTransient,
  reindexDocument,
  uploadDocument,
} from "@/lib/documents";

const FALLBACK_CONFIG: DocumentConfiguration = {
  allowedExtensions: [".txt", ".md", ".pdf"],
  maxFileSizeBytes: 10 * 1024 * 1024,
  maxFileNameLength: 255,
  allowedDocumentTypes: [...DOCUMENT_TYPES],
};

const POLL_INTERVAL_MS = 1500;
const CHUNK_PAGE_SIZE = 50;

type TextView = { documentId: string; content: DocumentContent | null };
type ChunkView = { documentId: string; fileName: string; items: DocumentChunk[]; total: number };

function errorMessage(error: unknown, fallback: string): string {
  return error instanceof Error ? error.message : fallback;
}

function formatBytes(bytes: number): string {
  if (bytes === 0) {
    return "0 B";
  }

  const units = ["B", "KB", "MB", "GB"];
  const index = Math.min(Math.floor(Math.log(bytes) / Math.log(1024)), units.length - 1);
  const value = bytes / Math.pow(1024, index);

  return `${value.toFixed(index === 0 ? 0 : 1)} ${units[index]}`;
}

function formatDate(value: string | null): string {
  if (!value) {
    return "-";
  }

  const date = new Date(value);

  return Number.isNaN(date.getTime()) ? value : date.toLocaleString();
}

export default function DocumentsSection() {
  const [config, setConfig] = useState<DocumentConfiguration>(FALLBACK_CONFIG);

  const [documents, setDocuments] = useState<DocumentSummary[]>([]);
  const [isLoadingDocuments, setIsLoadingDocuments] = useState(false);
  const [listError, setListError] = useState<string | null>(null);

  const [selectedFile, setSelectedFile] = useState<File | null>(null);
  const [docType, setDocType] = useState<string>("Other");
  const [tags, setTags] = useState("");
  const [documentDate, setDocumentDate] = useState("");
  const [cloudAllowed, setCloudAllowed] = useState(false);
  const [isUploading, setIsUploading] = useState(false);
  const [uploadMessage, setUploadMessage] = useState<string | null>(null);
  const [uploadError, setUploadError] = useState<string | null>(null);

  const [textView, setTextView] = useState<TextView | null>(null);
  const [isLoadingContent, setIsLoadingContent] = useState(false);
  const [contentError, setContentError] = useState<string | null>(null);

  const [chunkView, setChunkView] = useState<ChunkView | null>(null);
  const [isLoadingChunks, setIsLoadingChunks] = useState(false);
  const [chunkError, setChunkError] = useState<string | null>(null);

  const [busyDocumentId, setBusyDocumentId] = useState<string | null>(null);

  const hasTransientDocuments = documents.some((document) => isTransient(document.status));

  useEffect(() => {
    void getDocumentConfiguration()
      .then(setConfig)
      .catch(() => setConfig(FALLBACK_CONFIG));
  }, []);

  const refreshDocuments = useCallback(async (silent = false) => {
    if (!silent) {
      setIsLoadingDocuments(true);
      setListError(null);
    }

    try {
      setDocuments(await getDocuments());
    } catch (error) {
      if (!silent) {
        setListError(errorMessage(error, "Failed to load uploaded documents."));
      }
    } finally {
      if (!silent) {
        setIsLoadingDocuments(false);
      }
    }
  }, []);

  useEffect(() => {
    const timeoutId = window.setTimeout(() => void refreshDocuments(), 0);
    return () => window.clearTimeout(timeoutId);
  }, [refreshDocuments]);

  // Poll while any document is still being ingested.
  useEffect(() => {
    if (!hasTransientDocuments) {
      return;
    }

    const intervalId = window.setInterval(() => void refreshDocuments(true), POLL_INTERVAL_MS);
    return () => window.clearInterval(intervalId);
  }, [hasTransientDocuments, refreshDocuments]);

  const allowedExtensionsLabel = useMemo(
    () => config.allowedExtensions.join(", "),
    [config.allowedExtensions],
  );

  function validateFile(file: File): string | null {
    const extension = file.name.slice(file.name.lastIndexOf(".")).toLowerCase();

    if (!config.allowedExtensions.includes(extension)) {
      return `Unsupported file type. Allowed file types: ${allowedExtensionsLabel}.`;
    }

    if (file.name.length > config.maxFileNameLength) {
      return `The file name is too long. Maximum length is ${config.maxFileNameLength} characters.`;
    }

    if (file.size === 0) {
      return "The selected file is empty. Please choose a non-empty file.";
    }

    if (file.size > config.maxFileSizeBytes) {
      return `The selected file is too large. Maximum size is ${formatBytes(config.maxFileSizeBytes)}.`;
    }

    return null;
  }

  function handleFileChange(event: ChangeEvent<HTMLInputElement>) {
    setUploadMessage(null);
    setUploadError(null);

    const file = event.target.files?.[0] ?? null;
    setSelectedFile(file);

    if (file) {
      setUploadError(validateFile(file));
    }
  }

  async function handleUpload() {
    if (!selectedFile) {
      setUploadError("Select a file before uploading.");
      return;
    }

    const validationError = validateFile(selectedFile);
    if (validationError) {
      setUploadError(validationError);
      return;
    }

    setIsUploading(true);
    setUploadMessage(null);
    setUploadError(null);

    try {
      const result = await uploadDocument(selectedFile, { docType, tags, documentDate, cloudAllowed });

      setUploadMessage(
        result.status === "Ready"
          ? `"${result.originalFileName}" was already uploaded; showing the existing document.`
          : `Uploaded "${result.originalFileName}" (${result.status}). Processing continues in the background.`,
      );

      setSelectedFile(null);
      setTags("");
      setDocumentDate("");
      setCloudAllowed(false);
      const input = document.getElementById("document-file-input") as HTMLInputElement | null;
      if (input) {
        input.value = "";
      }

      await refreshDocuments(true);
    } catch (error) {
      setUploadError(errorMessage(error, "Failed to upload document."));
    } finally {
      setIsUploading(false);
    }
  }

  async function handleViewText(document: DocumentSummary) {
    setTextView({ documentId: document.id, content: null });
    setIsLoadingContent(true);
    setContentError(null);

    try {
      const content = await getDocumentContent(document.id);
      setTextView({ documentId: document.id, content });
    } catch (error) {
      setTextView(null);
      setContentError(errorMessage(error, "Failed to load extracted text."));
    } finally {
      setIsLoadingContent(false);
    }
  }

  async function handleViewChunks(document: DocumentSummary) {
    setChunkView({ documentId: document.id, fileName: document.originalFileName, items: [], total: 0 });
    setIsLoadingChunks(true);
    setChunkError(null);

    try {
      const result = await getDocumentChunks(document.id, 0, CHUNK_PAGE_SIZE);
      setChunkView({
        documentId: document.id,
        fileName: document.originalFileName,
        items: result.items,
        total: result.total,
      });
    } catch (error) {
      setChunkView(null);
      setChunkError(errorMessage(error, "Failed to load document chunks."));
    } finally {
      setIsLoadingChunks(false);
    }
  }

  async function handleLoadMoreChunks() {
    if (!chunkView) {
      return;
    }

    setIsLoadingChunks(true);
    setChunkError(null);

    try {
      const result = await getDocumentChunks(chunkView.documentId, chunkView.items.length, CHUNK_PAGE_SIZE);
      setChunkView({ ...chunkView, items: [...chunkView.items, ...result.items], total: result.total });
    } catch (error) {
      setChunkError(errorMessage(error, "Failed to load more chunks."));
    } finally {
      setIsLoadingChunks(false);
    }
  }

  async function handleReindex(document: DocumentSummary) {
    setBusyDocumentId(document.id);
    setUploadError(null);
    setListError(null);

    try {
      await reindexDocument(document.id);
      await refreshDocuments(true);
    } catch (error) {
      setListError(errorMessage(error, "Failed to reindex document."));
    } finally {
      setBusyDocumentId(null);
    }
  }

  async function handleDelete(document: DocumentSummary) {
    const confirmed = window.confirm(
      `Delete "${document.originalFileName}"? This removes the database rows and the stored file.`,
    );

    if (!confirmed) {
      return;
    }

    setBusyDocumentId(document.id);
    setUploadMessage(null);
    setListError(null);

    try {
      await deleteDocument(document.id);

      if (textView?.documentId === document.id) {
        setTextView(null);
      }

      if (chunkView?.documentId === document.id) {
        setChunkView(null);
      }

      await refreshDocuments(true);
    } catch (error) {
      setListError(errorMessage(error, "Failed to delete document."));
    } finally {
      setBusyDocumentId(null);
    }
  }

  return (
    <section className="documents-section">
      <div className="section-heading">
        <div>
          <h2>Document ingestion</h2>
          <p className="muted">
            Upload files to extract text per page and build retrieval chunks. Processing runs in a
            background worker; the list refreshes automatically until a document is ready.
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
          accept={config.allowedExtensions.join(",")}
          onChange={handleFileChange}
          disabled={isUploading}
        />
        <p className="muted">Allowed file types: {allowedExtensionsLabel}</p>
        <p className="muted">Maximum file size: {formatBytes(config.maxFileSizeBytes)}</p>

        <div className="metadata-grid">
          <label className="field">
            <span className="field-label">Type</span>
            <select value={docType} onChange={(event) => setDocType(event.target.value)} disabled={isUploading}>
              {config.allowedDocumentTypes.map((type) => (
                <option key={type} value={type}>
                  {type}
                </option>
              ))}
            </select>
          </label>

          <label className="field">
            <span className="field-label">Tags (comma separated)</span>
            <input
              type="text"
              value={tags}
              placeholder="e.g. 2025, renewal"
              onChange={(event) => setTags(event.target.value)}
              disabled={isUploading}
            />
          </label>

          <label className="field">
            <span className="field-label">Document date</span>
            <input
              type="date"
              value={documentDate}
              onChange={(event) => setDocumentDate(event.target.value)}
              disabled={isUploading}
            />
          </label>
        </div>

        <label className="checkbox-field">
          <input
            type="checkbox"
            checked={cloudAllowed}
            onChange={(event) => setCloudAllowed(event.target.checked)}
            disabled={isUploading}
          />
          <span>
            Allow this document to be sent to a cloud service
            <span className="muted compact">
              {" "}Only used in AllowCloud privacy mode; Medical and Tax documents always stay local.
            </span>
          </span>
        </label>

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
        {uploadError && (
          <p className="bad document-message" role="alert">
            {uploadError}
          </p>
        )}
      </article>

      <article className="card">
        <h3>Uploaded documents</h3>

        {listError && (
          <p className="bad document-message" role="alert">
            {listError}
          </p>
        )}

        {isLoadingDocuments ? (
          <p className="muted">Loading documents...</p>
        ) : documents.length === 0 ? (
          <p className="muted">No documents uploaded yet.</p>
        ) : (
          <div className="documents-table-wrapper">
            <table className="documents-table">
              <thead>
                <tr>
                  <th>File</th>
                  <th>Type</th>
                  <th>Size</th>
                  <th>Pages</th>
                  <th>Status</th>
                  <th>Uploaded</th>
                  <th>Actions</th>
                </tr>
              </thead>
              <tbody>
                {documents.map((document) => {
                  const transient = isTransient(document.status);
                  const busy = busyDocumentId === document.id;

                  return (
                    <tr key={document.id}>
                      <td>
                        <div>
                          {document.originalFileName}
                          {document.version > 1 && (
                            <span className="version-tag" title="Uploaded version of this file name">
                              v{document.version}
                            </span>
                          )}
                        </div>
                        {document.tags.length > 0 && (
                          <div className="tag-list">
                            {document.tags.map((tag) => (
                              <span key={tag} className="tag">
                                {tag}
                              </span>
                            ))}
                          </div>
                        )}
                      </td>
                      <td>{document.docType}</td>
                      <td>{formatBytes(document.fileSizeBytes)}</td>
                      <td>{document.pageCount || "-"}</td>
                      <td>
                        <span className={`status-badge status-${document.status.toLowerCase()}`}>
                          {document.status === "Embedding"
                            ? `Embedding ${document.embeddedChunkCount}/${document.chunkCount}`
                            : document.status}
                        </span>
                        {document.status === "Embedding" && (
                          <p className="muted compact">
                            {document.embeddedChunkCount} of {document.chunkCount} chunks embedded
                          </p>
                        )}
                        {document.status === "Ready" && document.chunkCount > 0 && document.embeddedChunkCount === 0 && (
                          <p className="muted compact">
                            No vectors (keyword-only search){document.cloudAllowed ? "" : " \u00b7 cloud not allowed"}
                          </p>
                        )}
                        {document.status === "Ready" && document.embeddingModel && (
                          <p className="muted compact">
                            {document.embeddedChunkCount}/{document.chunkCount} vectors &middot; {document.embeddingModel}
                          </p>
                        )}
                        {document.errorMessage && document.status !== "Ready" && document.status !== "Quarantined" && (
                          <p className="bad compact">{document.errorMessage}</p>
                        )}
                        {document.status === "Quarantined" && (
                          <div role="status">
                            <p className="bad compact">
                              Quarantined: {document.quarantineReason ?? "the file could not be read"}
                            </p>
                            <p className="muted compact">
                              Fix the file (for a password-protected PDF, save it again without the password),
                              then upload the new copy. Delete removes this one.
                            </p>
                          </div>
                        )}
                        {document.status === "Superseded" && (
                          <p className="muted compact">
                            Replaced by a newer upload of this file name. Not searched.
                          </p>
                        )}
                        {document.status === "Ready" && document.warning && (
                          <p className="document-warning compact" role="status">
                            {document.warning}
                          </p>
                        )}
                      </td>
                      <td>{formatDate(document.createdAtUtc)}</td>
                      <td>
                        <div className="document-actions">
                          <button
                            type="button"
                            className="refresh"
                            onClick={() => void handleViewText(document)}
                            disabled={isLoadingContent && textView?.documentId === document.id}
                          >
                            {isLoadingContent && textView?.documentId === document.id ? "Loading..." : "View text"}
                          </button>
                          <button
                            type="button"
                            className="refresh"
                            onClick={() => void handleViewChunks(document)}
                            disabled={transient || (isLoadingChunks && chunkView?.documentId === document.id)}
                          >
                            {isLoadingChunks && chunkView?.documentId === document.id ? "Loading..." : "View chunks"}
                          </button>
                          <button
                            type="button"
                            className="refresh"
                            onClick={() => void handleReindex(document)}
                            disabled={transient || busy || (document.status !== "Ready" && document.status !== "Failed")}
                            title="Re-run extraction and chunking for this document"
                          >
                            {busy ? "Working..." : "Reindex"}
                          </button>
                          <button
                            type="button"
                            className="danger"
                            onClick={() => void handleDelete(document)}
                            disabled={busy}
                          >
                            {busy ? "Working..." : "Delete"}
                          </button>
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </article>

      <article className="card">
        <h3>Extracted text preview</h3>

        {contentError && (
          <p className="bad document-message" role="alert">
            {contentError}
          </p>
        )}

        {!textView && !contentError && !isLoadingContent && (
          <p className="muted">Select &ldquo;View text&rdquo; for a document.</p>
        )}

        {isLoadingContent && <p className="muted">Loading extracted text...</p>}

        {textView?.content && !isLoadingContent && (
          <>
            <p className="muted">
              {textView.content.originalFileName} &mdash; {textView.content.status}
              {textView.content.pages.length > 0 &&
                ` — ${textView.content.pages.length} page${textView.content.pages.length === 1 ? "" : "s"}`}
            </p>

            {textView.content.warning && (
              <p className="document-warning" role="status">
                {textView.content.warning}
              </p>
            )}

            {textView.content.status === "Failed" || textView.content.status === "Quarantined" ? (
              <p className="bad">
                {textView.content.errorMessage ?? "Extraction did not produce any text."}
              </p>
            ) : isTransient(textView.content.status) ? (
              <p className="muted">This document is still being processed.</p>
            ) : (
              textView.content.pages.map((page) => (
                <div key={page.pageNumber} className="page-block">
                  <p className="page-label">
                    Page {page.pageNumber} &middot; {page.extractionMethod.toLowerCase()}
                    {page.ocrConfidence !== null && ` · ${Math.round(page.ocrConfidence)} % confidence`}
                  </p>
                  <pre className="text-preview">{page.text}</pre>
                </div>
              ))
            )}
          </>
        )}
      </article>

      <article className="card">
        <h3>Document chunks</h3>

        {chunkError && (
          <p className="bad document-message" role="alert">
            {chunkError}
          </p>
        )}

        {!chunkView && !chunkError && !isLoadingChunks && (
          <p className="muted">Select &ldquo;View chunks&rdquo; for a processed document.</p>
        )}

        {isLoadingChunks && chunkView?.items.length === 0 && <p className="muted">Loading document chunks...</p>}

        {chunkView && chunkView.items.length === 0 && !isLoadingChunks && (
          <p className="muted">No chunks found for {chunkView.fileName}.</p>
        )}

        {chunkView && chunkView.items.length > 0 && (
          <>
            <p className="muted">
              {chunkView.fileName} &mdash; showing {chunkView.items.length} of {chunkView.total} chunks
            </p>
            <div className="chunks-list">
              {chunkView.items.map((chunk) => (
                <article key={chunk.id} className="chunk-card">
                  <div className="chunk-meta">
                    <strong>Chunk {chunk.chunkIndex}</strong>
                    <span>
                      Pages {chunk.pageStart}
                      {chunk.pageEnd !== chunk.pageStart ? `–${chunk.pageEnd}` : ""}
                    </span>
                    <span>
                      Offsets {chunk.startOffset}–{chunk.endOffset}
                    </span>
                    <span>{chunk.characterCount} characters</span>
                    {chunk.embeddedModels.length > 0 ? (
                      <span className="good">Embedded &middot; {chunk.embeddedModels.join(", ")}</span>
                    ) : (
                      <span className="muted">Not embedded</span>
                    )}
                  </div>
                  {chunk.sectionPath && <p className="muted compact">Section: {chunk.sectionPath}</p>}
                  {chunk.contextHeader && (
                    <p className="muted compact">Embedded with header: {chunk.contextHeader}</p>
                  )}
                  <pre className="chunk-preview">{chunk.textContent}</pre>
                </article>
              ))}
            </div>
            {chunkView.items.length < chunkView.total && (
              <button type="button" className="refresh" onClick={() => void handleLoadMoreChunks()} disabled={isLoadingChunks}>
                {isLoadingChunks ? "Loading..." : "Load more chunks"}
              </button>
            )}
          </>
        )}
      </article>
    </section>
  );
}
