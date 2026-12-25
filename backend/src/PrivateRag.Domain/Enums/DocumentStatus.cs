namespace PrivateRag.Domain.Enums;

/// <summary>
/// Ingestion lifecycle. Transient states (Uploaded..Embedding) mean the
/// background worker still has work to do for the document.
/// </summary>
public enum DocumentStatus
{
    Uploaded = 0,
    Extracting = 1,
    Chunking = 2,
    Embedding = 3,
    Ready = 4,
    Failed = 5,
    Quarantined = 6,

    /// <summary>
    /// A newer upload with the same file name replaced this one (Vault §5.2, ADR-0018). Terminal:
    /// the row and its chunks stay, but they are never searched, reindexed or re-embedded.
    /// </summary>
    Superseded = 7
}

public static class DocumentStatusExtensions
{
    public static bool IsTransient(this DocumentStatus status) =>
        status is DocumentStatus.Uploaded
            or DocumentStatus.Extracting
            or DocumentStatus.Chunking
            or DocumentStatus.Embedding;
}
