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
        DateTimeOffset now,
        bool cloudAllowed = false,
        int version = 1)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Document id cannot be empty.", nameof(id));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(originalFileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(storedFileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentHash);
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);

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
            CloudAllowed = cloudAllowed,
            Version = version,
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

    /// <summary>
    /// The user allowed this document's text to be sent to a cloud provider (ADR-0015). Default false:
    /// local models only. Only matters when <c>Privacy:Mode</c> is <c>AllowCloud</c>.
    /// </summary>
    public bool CloudAllowed { get; private set; }

    /// <summary>1 for the first upload of this file name; +1 for each later upload with the same name.</summary>
    public int Version { get; private set; } = 1;

    /// <summary>The document that replaced this one, or null while this version is the current one.</summary>
    public Guid? SupersededById { get; private set; }

    public int PageCount { get; private set; }

    /// <summary>Number of chunks created by the last successful run.</summary>
    public int ChunkCount { get; private set; }

    /// <summary>Number of chunks that have a stored vector for <see cref="EmbeddingModelId"/>.</summary>
    public int EmbeddedChunkCount { get; private set; }

    /// <summary>Model that embedded the chunks; null when embedding was disabled or the run failed.</summary>
    public string? EmbeddingModelId { get; private set; }

    public DocumentStatus Status { get; private set; } = DocumentStatus.Uploaded;

    public string? ErrorMessage { get; private set; }

    public string? QuarantineReason { get; private set; }

    /// <summary>
    /// User-facing ingestion warning (e.g. low OCR confidence, ADR-0013). Does not affect the status.
    /// </summary>
    public string? Warning { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset? UpdatedAtUtc { get; private set; }

    public DateTimeOffset? ProcessedAtUtc { get; private set; }

    public List<DocumentPage> Pages { get; private set; } = [];

    public List<DocumentChunk> Chunks { get; private set; } = [];

    public bool IsTransient => Status.IsTransient();

    /// <summary>Maximum warning length; matches the database column.</summary>
    public const int MaxWarningLength = 500;

    public bool CanReindex => Status is DocumentStatus.Ready or DocumentStatus.Failed;

    public bool IsSuperseded => Status == DocumentStatus.Superseded;

    public void StartExtraction(DateTimeOffset now) => MoveTo(DocumentStatus.Extracting, now);

    public void StartChunking(DateTimeOffset now) => MoveTo(DocumentStatus.Chunking, now);

    public void StartEmbedding(DateTimeOffset now) => MoveTo(DocumentStatus.Embedding, now);

    /// <summary>Reports embedding progress so the UI can show "Embedding 12/45".</summary>
    public void ReportEmbeddingProgress(int chunkCount, int embeddedChunkCount, DateTimeOffset now)
    {
        if (Status != DocumentStatus.Embedding)
        {
            throw new InvalidOperationException($"Cannot report embedding progress for a {Status} document.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(chunkCount);
        ArgumentOutOfRangeException.ThrowIfNegative(embeddedChunkCount);
        if (embeddedChunkCount > chunkCount)
        {
            throw new ArgumentOutOfRangeException(nameof(embeddedChunkCount), "Embedded chunks cannot exceed the chunk count.");
        }

        ChunkCount = chunkCount;
        EmbeddedChunkCount = embeddedChunkCount;
        UpdatedAtUtc = now;
    }

    /// <summary>
    /// Marks the document ready. <paramref name="embeddingModelId"/> is the model that embedded
    /// every chunk, or null when embedding was disabled for this run.
    /// </summary>
    public void MarkReady(int pageCount, int chunkCount, string? embeddingModelId, DateTimeOffset now)
    {
        if (IsSuperseded)
        {
            throw new InvalidOperationException("A superseded document cannot become ready.");
        }

        if (Status != DocumentStatus.Chunking && Status != DocumentStatus.Embedding)
        {
            throw new InvalidOperationException($"Cannot mark a {Status} document as ready.");
        }

        if (Status == DocumentStatus.Chunking && embeddingModelId is not null)
        {
            throw new InvalidOperationException("A document that was not embedded cannot record an embedding model.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(chunkCount);

        if (Status == DocumentStatus.Embedding &&
            (string.IsNullOrWhiteSpace(embeddingModelId) || EmbeddedChunkCount != chunkCount))
        {
            throw new InvalidOperationException("A document can only become ready once every chunk is embedded.");
        }

        PageCount = pageCount;
        ChunkCount = chunkCount;
        EmbeddedChunkCount = embeddingModelId is null ? 0 : EmbeddedChunkCount;
        EmbeddingModelId = embeddingModelId;
        Status = DocumentStatus.Ready;
        ErrorMessage = null;
        ProcessedAtUtc = now;
        UpdatedAtUtc = now;
    }

    public void MarkFailed(string message, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        if (IsSuperseded)
        {
            // Superseded wins over a late failure from an ingestion run that was still in flight.
            return;
        }

        if (Status is DocumentStatus.Ready)
        {
            throw new InvalidOperationException("A ready document cannot be marked as failed.");
        }

        Status = DocumentStatus.Failed;
        ErrorMessage = message;
        UpdatedAtUtc = now;
    }

    /// <summary>Sets or clears the ingestion warning; cleared automatically when the document is reindexed.</summary>
    public void SetWarning(string? warning, DateTimeOffset now)
    {
        if (warning is { Length: > MaxWarningLength })
        {
            throw new ArgumentException($"The warning cannot be longer than {MaxWarningLength} characters.", nameof(warning));
        }

        Warning = string.IsNullOrWhiteSpace(warning) ? null : warning.Trim();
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

    /// <summary>
    /// Replaced by a newer upload with the same file name (ADR-0018). Allowed from any status,
    /// including one still being ingested; the running processor then stops at its next status change.
    /// </summary>
    public void MarkSuperseded(Guid supersededById, DateTimeOffset now)
    {
        if (supersededById == Guid.Empty)
        {
            throw new ArgumentException("Superseding document id cannot be empty.", nameof(supersededById));
        }

        if (supersededById == Id)
        {
            throw new ArgumentException("A document cannot supersede itself.", nameof(supersededById));
        }

        Status = DocumentStatus.Superseded;
        SupersededById = supersededById;
        ErrorMessage = null;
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
        Warning = null;
        ProcessedAtUtc = null;
        PageCount = 0;
        ChunkCount = 0;
        EmbeddedChunkCount = 0;
        EmbeddingModelId = null;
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
