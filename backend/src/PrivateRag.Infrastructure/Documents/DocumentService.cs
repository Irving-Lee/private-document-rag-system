namespace PrivateRag.Infrastructure.Documents;

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Documents;
using PrivateRag.Application.Ingestion;
using PrivateRag.Domain.Entities;
using PrivateRag.Domain.Enums;
using PrivateRag.Infrastructure.Persistence;

public sealed class DocumentService : IDocumentService
{
    private const string DuplicateHashConstraint = "ux_documents_content_hash";

    private readonly AppDbContext _db;
    private readonly IFileStorage _fileStorage;
    private readonly IIngestionQueue _ingestionQueue;
    private readonly DocumentStorageOptions _options;
    private readonly ILogger<DocumentService> _logger;

    public DocumentService(
        AppDbContext db,
        IFileStorage fileStorage,
        IIngestionQueue ingestionQueue,
        IOptions<DocumentStorageOptions> options,
        ILogger<DocumentService> logger)
    {
        _db = db;
        _fileStorage = fileStorage;
        _ingestionQueue = ingestionQueue;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<UploadResultDto> UploadAsync(
        Stream content,
        string originalFileName,
        long fileSizeBytes,
        UploadDocumentOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        var safeOriginalFileName = Path.GetFileName(originalFileName);
        var validationError = DocumentValidator.Validate(safeOriginalFileName, fileSizeBytes, _options);
        if (validationError is not null)
        {
            throw new DocumentValidationException(validationError);
        }

        var extension = Path.GetExtension(safeOriginalFileName).ToLowerInvariant();
        var (docType, tags) = ParseMetadata(options);

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);

        if (buffer.Length == 0)
        {
            throw new DocumentValidationException("The uploaded file is empty.");
        }

        if (buffer.Length > _options.MaxFileSizeBytes)
        {
            throw new DocumentValidationException(
                $"The uploaded file is too large. Maximum allowed size is {DocumentValidator.FormatSize(_options.MaxFileSizeBytes)}.");
        }

        var contentHash = Convert.ToHexStringLower(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)));

        var duplicate = await FindByHashAsync(contentHash, cancellationToken);
        if (duplicate is not null)
        {
            return new UploadResultDto(ToSummary(duplicate), IsDuplicate: true);
        }

        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        // Vault §5.2 (ADR-0018): a different file with the same name is a new version; the
        // previous one is deactivated (superseded) in the same transaction, so it is never searched.
        var sameName = await _db.Documents
            .Where(document => document.OriginalFileName.ToLower() == safeOriginalFileName.ToLower() &&
                               document.Status != DocumentStatus.Superseded)
            .ToListAsync(cancellationToken);
        var version = sameName.Count == 0 ? 1 : sameName.Max(document => document.Version) + 1;

        var storedFileName = $"{id:N}{extension}";
        buffer.Position = 0;
        await _fileStorage.SaveAsync(storedFileName, buffer, cancellationToken);

        var document = Document.Create(
            id,
            safeOriginalFileName,
            storedFileName,
            contentHash,
            ResolveContentType(extension),
            extension,
            buffer.Length,
            docType,
            tags,
            options.DocumentDate,
            now,
            options.CloudAllowed,
            version);

        foreach (var older in sameName)
        {
            older.MarkSuperseded(id, now);
        }

        _db.Documents.Add(document);

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsContentHashViolation(exception))
        {
            // A concurrent upload of the same file won the race; treat ours as the duplicate.
            _fileStorage.Delete(storedFileName);
            _db.Entry(document).State = EntityState.Detached;

            duplicate = await FindByHashAsync(contentHash, cancellationToken);
            if (duplicate is not null)
            {
                return new UploadResultDto(ToSummary(duplicate), IsDuplicate: true);
            }

            throw;
        }
        catch
        {
            _fileStorage.Delete(storedFileName);
            throw;
        }

        if (sameName.Count > 0)
        {
            _logger.LogInformation(
                "Upload: document {DocumentId} is version {Version}; superseded {Count} earlier version(s)",
                document.Id,
                version,
                sameName.Count);
        }

        await _ingestionQueue.EnqueueAsync(document.Id, cancellationToken);
        return new UploadResultDto(ToSummary(document), IsDuplicate: false);
    }

    public async Task<IReadOnlyList<DocumentSummaryDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var documents = await _db.Documents
            .AsNoTracking()
            .OrderByDescending(document => document.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        return documents.Select(ToSummary).ToList();
    }

    public async Task<DocumentSummaryDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var document = await _db.Documents
            .AsNoTracking()
            .FirstOrDefaultAsync(document => document.Id == id, cancellationToken);

        return document is null ? null : ToSummary(document);
    }

    public async Task<DocumentContentDto?> GetContentAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var document = await _db.Documents
            .AsNoTracking()
            .FirstOrDefaultAsync(document => document.Id == id, cancellationToken);

        if (document is null)
        {
            return null;
        }

        var pages = await _db.DocumentPages
            .AsNoTracking()
            .Where(page => page.DocumentId == id)
            .OrderBy(page => page.PageNumber)
            .Select(page => new DocumentPageDto(
                page.PageNumber,
                page.ExtractedText,
                page.ExtractionMethod.ToString(),
                page.OcrConfidence))
            .ToListAsync(cancellationToken);

        return new DocumentContentDto(
            document.Id,
            document.OriginalFileName,
            document.Status.ToString(),
            document.ErrorMessage,
            document.Warning,
            pages);
    }

    public async Task<DocumentSummaryDto> RequestReindexAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var document = await _db.Documents.FirstOrDefaultAsync(document => document.Id == id, cancellationToken)
            ?? throw new DocumentNotFoundException(id);

        if (!document.CanReindex)
        {
            throw new DocumentConflictException(
                $"A document with status '{document.Status}' cannot be reindexed.");
        }

        document.RequestReindex(DateTimeOffset.UtcNow);
        await _db.SaveChangesAsync(cancellationToken);
        await _ingestionQueue.EnqueueAsync(document.Id, cancellationToken);

        return ToSummary(document);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var document = await _db.Documents.FirstOrDefaultAsync(document => document.Id == id, cancellationToken);

        if (document is null)
        {
            return false;
        }

        // Remove the file first so a failure here leaves the record intact for a retry.
        _fileStorage.Delete(document.StoredFileName);

        _db.Documents.Remove(document);

        // Complete deletion (FR-7): audit records and conversations forget the document too.
        // Pages, chunks and vectors go with the row (cascade).
        await ScrubAuditAsync(id, cancellationToken);
        await ScrubConversationsAsync(id, cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);

        return true;
    }

    private async Task ScrubAuditAsync(Guid documentId, CancellationToken cancellationToken)
    {
        var audits = await _db.QueryAudits
            .Include(audit => audit.Documents)
            .Where(audit => audit.Documents.Any(link => link.DocumentId == documentId))
            .ToListAsync(cancellationToken);

        if (audits.Count == 0)
        {
            return;
        }

        var chunkIds = await _db.DocumentChunks
            .Where(chunk => chunk.DocumentId == documentId)
            .Select(chunk => chunk.Id)
            .ToListAsync(cancellationToken);

        var removed = 0;
        foreach (var audit in audits)
        {
            if (audit.RemoveDocument(documentId, chunkIds))
            {
                _db.QueryAudits.Remove(audit);
                removed++;
            }
        }

        _logger.LogInformation(
            "Deletion: removed document {DocumentId} from {Updated} audit record(s), {Removed} of them deleted entirely",
            documentId,
            audits.Count,
            removed);
    }

    private async Task ScrubConversationsAsync(Guid documentId, CancellationToken cancellationToken)
    {
        var messages = await _db.ConversationMessages
            .Where(message => message.SourcesJson != "[]")
            .ToListAsync(cancellationToken);

        var updated = 0;
        foreach (var message in messages)
        {
            if (ConversationSourceScrubber.RemoveDocument(message.SourcesJson, documentId) is { } scrubbed)
            {
                message.ReplaceSources(scrubbed);
                updated++;
            }
        }

        if (updated > 0)
        {
            _logger.LogInformation("Deletion: removed document {DocumentId} from {Count} stored answer(s)", documentId, updated);
        }
    }

    public DocumentConfigurationDto GetConfiguration() => new(
        _options.AllowedExtensions.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
        _options.MaxFileSizeBytes,
        DocumentStorageOptions.MaxFileNameLength,
        Enum.GetNames<DocumentType>());

    private async Task<Document?> FindByHashAsync(string contentHash, CancellationToken cancellationToken) =>
        await _db.Documents
            .AsNoTracking()
            .FirstOrDefaultAsync(document => document.ContentHash == contentHash, cancellationToken);

    private static bool IsContentHashViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres &&
        string.Equals(postgres.ConstraintName, DuplicateHashConstraint, StringComparison.Ordinal);

    private static (DocumentType DocType, List<string> Tags) ParseMetadata(UploadDocumentOptions options)
    {
        var docType = DocumentType.Other;

        if (!string.IsNullOrWhiteSpace(options.DocType) &&
            !Enum.TryParse(options.DocType.Trim(), ignoreCase: true, out docType))
        {
            throw new DocumentValidationException(
                $"Unknown document type '{options.DocType}'. Allowed types: {string.Join(", ", Enum.GetNames<DocumentType>())}.");
        }

        var tags = options.Tags
            .Select(tag => tag.Trim())
            .Where(tag => tag.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (tags.Count > DocumentStorageOptions.MaxTagCount)
        {
            throw new DocumentValidationException($"At most {DocumentStorageOptions.MaxTagCount} tags are allowed.");
        }

        if (tags.Any(tag => tag.Length > DocumentStorageOptions.MaxTagLength))
        {
            throw new DocumentValidationException(
                $"Tags must be {DocumentStorageOptions.MaxTagLength} characters or fewer.");
        }

        return (docType, tags);
    }

    private static DocumentSummaryDto ToSummary(Document document) => new(
        document.Id,
        document.OriginalFileName,
        document.ContentType,
        document.Extension,
        document.FileSizeBytes,
        document.Status.ToString(),
        document.DocType.ToString(),
        document.Tags.AsReadOnly(),
        document.DocumentDate,
        document.PageCount,
        document.ErrorMessage,
        document.QuarantineReason,
        document.ContentHash,
        document.CreatedAtUtc,
        document.UpdatedAtUtc,
        document.ProcessedAtUtc,
        document.ChunkCount,
        document.EmbeddedChunkCount,
        document.EmbeddingModelId,
        document.Warning,
        document.CloudAllowed,
        document.Version,
        document.SupersededById);

    private static string ResolveContentType(string extension) => extension switch
    {
        ".txt" => "text/plain",
        ".md" => "text/markdown",
        ".pdf" => "application/pdf",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        _ => "application/octet-stream"
    };
}
