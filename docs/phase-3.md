# Phase 3 — Document Chunking and Retrieval Preparation

## 1. Overview

Phase 3 introduces document chunking to the Private Document RAG System.

The system now splits extracted document text into ordered chunks and stores those chunks in PostgreSQL.

This prepares the project for future embedding generation and retrieval without introducing embeddings, vector search, or AI chat.

Chunk generation is performed synchronously as part of the existing successful document-processing flow.

## 2. What Phase 3 Adds

Phase 3 introduces the following capabilities:

- A `DocumentChunk` domain entity.
- A `document_chunks` PostgreSQL table.
- Fixed-size character-based chunking with overlap.
- Automatic chunk generation after successful text extraction.
- API endpoints to inspect and rebuild document chunks.
- Frontend chunk inspection.
- Documentation for the chunking strategy and its limitations.

## 3. Chunking Strategy

Phase 3 uses fixed-size character-based chunking with overlap.

### 3.1 Default Configuration

| Setting | Value |
|---|---:|
| Chunk size | 1,000 characters |
| Chunk overlap | 200 characters |
| Chunk step | 800 characters |

### 3.2 Chunking Example

For a document containing continuous text:

```text
Chunk 0: characters 0-999
Chunk 1: characters 800-1799
Chunk 2: characters 1600-2599
```

Each subsequent chunk starts 800 characters after the previous chunk's starting position.

The 200-character overlap preserves some surrounding context between adjacent chunks.

This strategy is simple, predictable, and sufficient for retrieval preparation.

## 4. Chunking Rules

The following rules apply:

1. Only successfully processed documents are eligible for chunking.
2. Documents must contain extracted text.
3. Existing chunks are deleted before rebuilding.
4. Chunks are ordered by `ChunkIndex`.
5. Character offsets are stored for each chunk.
6. Empty or whitespace-only chunks are ignored.

## 5. Database Storage

Phase 3 introduces the `DocumentChunk` domain entity and the corresponding PostgreSQL table:

```text
document_chunks
```

Each chunk stores the information required for future retrieval preparation.

Core data includes:

- Document identifier.
- Chunk index.
- Chunk text.
- Start character offset.
- End character offset.
- Character count.

The document identifier maintains the relationship between the original document and its chunks.

## 6. Backend API Endpoints

### 6.1 Get Chunks for a Document

```http
GET /api/documents/{id}/chunks
```

Returns the document's chunks ordered by `ChunkIndex`.

Expected behaviour:

- Returns `404` if the document does not exist.
- Returns an empty array if the document exists but has no chunks.
- Returns the chunks in their original document order.

### 6.2 Rebuild Chunks for a Document

```http
POST /api/documents/{id}/chunks/rebuild
```

Deletes existing chunks and rebuilds them using the stored extracted text.

Rebuild is allowed only when:

- The document exists.
- The document has `Processed` status.
- The document has extracted text content.

The response includes:

- Document ID.
- Chunk count.
- Chunk size.
- Chunk overlap.

## 7. Frontend Chunk Inspection

The document ingestion UI now includes chunk inspection.

Users can:

- View chunks for a selected document.
- See the chunk index.
- See the character range.
- See the character count.
- Preview individual chunk text.
- Rebuild chunks for processed documents.

This provides visibility into how uploaded documents are divided before future embedding generation.

## 8. Limitations

Phase 3 intentionally does not include:

### AI & Retrieval

- Embeddings.
- Vector search.
- Semantic search.
- pgvector.
- LLM integration.
- AI chat.
- RAG answer generation.
- Citation generation.

### Other Capabilities

- OCR.
- Authentication.
- Background processing.

## 9. Future Development Path

Phase 3 establishes the foundation for subsequent RAG capabilities.

| Phase | Scope |
|---|---|
| Phase 4 | Generate embeddings for document chunks |
| Phase 5 | Store and search embeddings |
| Phase 6 | Generate answers with citations |

## 10. Verification

### Backend

Run from the repository root:

```powershell
dotnet build backend/PrivateRag.slnx
dotnet test backend/PrivateRag.slnx
```

### Frontend

Run from the frontend directory:

```powershell
npm run build
npm run lint
```

### Manual Verification Checklist

- [ ] Upload a supported document.
- [ ] Verify successful text extraction.
- [ ] Verify chunks are automatically generated.
- [ ] Verify chunk indexes are sequential.
- [ ] Verify character offsets are correct.
- [ ] Verify chunk overlap is 200 characters.
- [ ] Retrieve chunks using the GET endpoint.
- [ ] Verify an existing document without chunks returns an empty array.
- [ ] Rebuild chunks using the POST endpoint.
- [ ] Verify old chunks are replaced rather than duplicated.
- [ ] Verify chunk inspection in the frontend.
- [ ] Verify chunk previews display the expected text.
- [ ] Verify documents without extracted text cannot be chunked.

---

**Phase 3 establishes document chunking as the next foundation for embedding generation and retrieval.**