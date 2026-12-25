namespace PrivateRag.Application.Documents;

public sealed record DocumentSummaryDto(
    Guid Id,
    string OriginalFileName,
    string ContentType,
    string Extension,
    long FileSizeBytes,
    string Status,
    string DocType,
    IReadOnlyList<string> Tags,
    DateOnly? DocumentDate,
    int PageCount,
    string? ErrorMessage,
    string? QuarantineReason,
    string ContentHash,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? UpdatedAtUtc,
    DateTimeOffset? ProcessedAtUtc,
    int ChunkCount,
    int EmbeddedChunkCount,
    string? EmbeddingModel,
    string? Warning,
    bool CloudAllowed,
    int Version = 1,
    Guid? SupersededById = null);

public sealed record UploadResultDto(DocumentSummaryDto Document, bool IsDuplicate);

public sealed record DocumentPageDto(
    int PageNumber,
    string Text,
    string ExtractionMethod,
    double? OcrConfidence);

public sealed record DocumentContentDto(
    Guid DocumentId,
    string OriginalFileName,
    string Status,
    string? ErrorMessage,
    string? Warning,
    IReadOnlyList<DocumentPageDto> Pages);

public sealed record DocumentChunkDto(
    Guid Id,
    Guid DocumentId,
    int ChunkIndex,
    string TextContent,
    int CharacterCount,
    int StartOffset,
    int EndOffset,
    int PageStart,
    int PageEnd,
    string? SectionPath,
    int? TokenCount,
    DateTimeOffset CreatedAt,
    string? ContextHeader,
    IReadOnlyList<string> EmbeddedModels);

public sealed record PagedResultDto<T>(IReadOnlyList<T> Items, int Total);

public sealed record DocumentConfigurationDto(
    IReadOnlyList<string> AllowedExtensions,
    long MaxFileSizeBytes,
    int MaxFileNameLength,
    IReadOnlyList<string> AllowedDocumentTypes);

/// <summary>Optional metadata supplied with an upload.</summary>
public sealed record UploadDocumentOptions(
    string? DocType,
    IReadOnlyList<string> Tags,
    DateOnly? DocumentDate,
    bool CloudAllowed = false);
