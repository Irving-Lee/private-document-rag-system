namespace PrivateRag.Application.Documents;

public sealed record DocumentSummaryDto(
    Guid Id,
    string OriginalFileName,
    string ContentType,
    string Extension,
    long FileSizeBytes,
    string Status,
    string? ErrorMessage,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? UpdatedAtUtc,
    DateTimeOffset? ProcessedAtUtc);

public sealed record UploadResultDto(
    Guid Id,
    string OriginalFileName,
    string Status,
    string? ErrorMessage,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ProcessedAtUtc);

public sealed record DocumentContentDto(
    Guid DocumentId,
    string OriginalFileName,
    string Status,
    string? ErrorMessage,
    string? ExtractedText);
