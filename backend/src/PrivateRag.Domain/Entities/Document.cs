namespace PrivateRag.Domain.Entities;

using PrivateRag.Domain.Enums;

/// <summary>
/// An uploaded document and its ingestion state.
/// Status changes go through the methods below so the lifecycle from the
/// design document (Uploaded -> Extracting -> Chunking -> Embedding -> Ready,
/// plus Failed and Quarantined) is enforced in one place.
/// </summary>
public sealed class Document
{
    private Document()
    {
    }

    public static Document Create(
        Guid id,
        string originalFileName,
        string storedFileName,
        string contentHash,
        string contentType,
        string extension,
        long fileSizeBytes,
        DocumentType docType,
        IEnumerable<string>? tags,
        DateOnly? documentDate,
        DateTimeOffset now)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Document id cannot be empty.", nameof(id));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(originalFileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(storedFileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentHash);

        return new Document
        {
            Id = id,
            OriginalFileName = originalFileName,
            StoredFileName = storedFileName,
            ContentHash = contentHash,
            ContentType = contentType,
            Extension = extension,
            FileSizeBytes = fileSizeBytes,
            DocType = docType,
            Tags = tags is null ? [] : [.. tags],
            DocumentDate = documentDate,
            Status = DocumentStatus.Uploaded,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
    }

    public Guid Id { get; private set; }

    public string OriginalFileName { get; private set; } = string.Empty;

    /// <summary>File name on disk. The storage layer resolves it to a full path.</summary>
    public string StoredFileName { get; private set; } = string.Empty;

    /// <summary>Lower-case hex SHA-256 of the file content, used for de-duplication.</summary>
    public string ContentHash { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;

    public string Extension { get; private set; } = string.Empty;

    public long FileSizeBytes { get; private set; }

    public DocumentType DocType { get; private set; }

    public List<string> Tags { get; private set; } = [];

    public DateOnly? DocumentDate { get; private set; }

    public int PageCount { get; private set; }

    public DocumentStatus Status { get; private set; } = DocumentStatus.Uploaded;

    public string? ErrorMessage { get; private set; }

    public string? QuarantineReason { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset? UpdatedAtUtc { get; private set; }

    public DateTimeOffset? ProcessedAtUtc { get; private set; }

    public List<DocumentPage> Pages { get; private set; } = [];

    public List<DocumentChunk> Chunks { get; private set; } = [];

    public bool IsTransient => Status.IsTransient();

    public bool CanReindex => Status is DocumentStatus.Ready or DocumentStatus.Failed;

    public void StartExtraction(DateTimeOffset now) => MoveTo(DocumentStatus.Extracting, now);

    public void StartChunking(DateTimeOffset now) => MoveTo(DocumentStatus.Chunking, now);

    /// <summary>Reserved for the embedding phase; no worker transitions here yet.</summary>
    public void StartEmbedding(DateTimeOffset now) => MoveTo(DocumentStatus.Embedding, now);

    public void MarkReady(int pageCount, DateTimeOffset now)
    {
        if (Status != DocumentStatus.Chunking && Status != DocumentStatus.Embedding)
        {
            throw new InvalidOperationException($"Cannot mark a {Status} document as ready.");
        }

        PageCount = pageCount;
        Status = DocumentStatus.Ready;
        ErrorMessage = null;
        ProcessedAtUtc = now;
        UpdatedAtUtc = now;
    }

    public void MarkFailed(string message, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        if (Status is DocumentStatus.Ready)
        {
            throw new InvalidOperationException("A ready document cannot be marked as failed.");
        }

        Status = DocumentStatus.Failed;
        ErrorMessage = message;
        UpdatedAtUtc = now;
    }

    public void Quarantine(string reason, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        Status = DocumentStatus.Quarantined;
        QuarantineReason = reason;
        ErrorMessage = reason;
        UpdatedAtUtc = now;
    }

    /// <summary>Puts a Ready or Failed document back into the queue.</summary>
    public void RequestReindex(DateTimeOffset now)
    {
        if (!CanReindex)
        {
            throw new InvalidOperationException($"A {Status} document cannot be reindexed.");
        }

        ResetToUploaded(now);
    }

    /// <summary>Used at startup to resume documents interrupted mid-ingestion.</summary>
    public void Resume(DateTimeOffset now)
    {
        if (!IsTransient)
        {
            throw new InvalidOperationException($"A {Status} document is not in a transient state.");
        }

        ResetToUploaded(now);
    }

    private void ResetToUploaded(DateTimeOffset now)
    {
        Status = DocumentStatus.Uploaded;
        ErrorMessage = null;
        QuarantineReason = null;
        ProcessedAtUtc = null;
        PageCount = 0;
        UpdatedAtUtc = now;
    }

    private void MoveTo(DocumentStatus next, DateTimeOffset now)
    {
        if (!IsTransient)
        {
            throw new InvalidOperationException($"Cannot move a {Status} document to {next}.");
        }

        Status = next;
        UpdatedAtUtc = now;
    }
}
