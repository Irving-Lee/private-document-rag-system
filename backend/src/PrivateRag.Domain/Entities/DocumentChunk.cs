namespace PrivateRag.Domain.Entities;

/// <summary>
/// A chunk of a document's extracted text.
/// Offsets are UTF-16 code-unit positions into the joined page text and use a
/// half-open range: <c>[StartOffset, EndOffset)</c>.
/// </summary>
public sealed class DocumentChunk
{
    private DocumentChunk()
    {
    }

    public DocumentChunk(
        Guid documentId,
        int chunkIndex,
        string textContent,
        int startOffset,
        int endOffset,
        int pageStart,
        int pageEnd,
        DateTimeOffset createdAt,
        string? sectionPath = null,
        int? tokenCount = null,
        string? contextHeader = null)
    {
        if (documentId == Guid.Empty)
        {
            throw new ArgumentException("Document id cannot be empty.", nameof(documentId));
        }

        if (chunkIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(chunkIndex), "Chunk index cannot be negative.");
        }

        if (string.IsNullOrWhiteSpace(textContent))
        {
            throw new ArgumentException("Chunk text content cannot be empty.", nameof(textContent));
        }

        if (startOffset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(startOffset), "Start offset cannot be negative.");
        }

        if (endOffset <= startOffset)
        {
            throw new ArgumentOutOfRangeException(nameof(endOffset), "End offset must be greater than the start offset.");
        }

        if (pageStart < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(pageStart), "Start page must be 1 or greater.");
        }

        if (pageEnd < pageStart)
        {
            throw new ArgumentOutOfRangeException(nameof(pageEnd), "End page cannot be before the start page.");
        }

        if (tokenCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tokenCount), "Token count cannot be negative.");
        }

        Id = Guid.NewGuid();
        DocumentId = documentId;
        ChunkIndex = chunkIndex;
        TextContent = textContent;
        CharacterCount = textContent.Length;
        StartOffset = startOffset;
        EndOffset = endOffset;
        PageStart = pageStart;
        PageEnd = pageEnd;
        SectionPath = sectionPath;
        TokenCount = tokenCount;
        ContextHeader = contextHeader;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public Guid DocumentId { get; private set; }

    public Document Document { get; private set; } = null!;

    public int ChunkIndex { get; private set; }

    public string TextContent { get; private set; } = string.Empty;

    public int CharacterCount { get; private set; }

    public int StartOffset { get; private set; }

    public int EndOffset { get; private set; }

    public int PageStart { get; private set; }

    public int PageEnd { get; private set; }

    public string? SectionPath { get; private set; }

    public int? TokenCount { get; private set; }

    /// <summary>"Title › Section path" prepended to the text before embedding (ADR-0008, D2).
    /// Citations show <see cref="TextContent"/> only.</summary>
    public string? ContextHeader { get; private set; }

    /// <summary>SHA-256 of the text that was embedded; lets reindexing reuse vectors for unchanged chunks.</summary>
    public string? EmbeddedTextHash { get; private set; }

    /// <summary>Records the SHA-256 (lower-case hex) of the exact text sent to the embedding model.</summary>
    public void RecordEmbeddedTextHash(string embeddedTextHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(embeddedTextHash);
        if (embeddedTextHash.Length != 64)
        {
            throw new ArgumentException("Embedded text hash must be a 64-character SHA-256 hex string.", nameof(embeddedTextHash));
        }

        EmbeddedTextHash = embeddedTextHash;
    }

    public DateTimeOffset CreatedAt { get; private set; }
}
