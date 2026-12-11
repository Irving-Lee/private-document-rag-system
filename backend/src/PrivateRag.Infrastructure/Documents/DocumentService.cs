using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.Documents;
using PrivateRag.Domain.Entities;
using PrivateRag.Domain.Enums;
using PrivateRag.Infrastructure.Persistence;

namespace PrivateRag.Infrastructure.Documents;

public sealed class DocumentService : IDocumentService
{
    private const string NoTextMessage =
        "No extractable text was found in this document. Phase 1 supports text-based files only and does not perform OCR.";

    private const string ExtractionFailedMessage =
        "Text extraction failed. The file was stored, but its text could not be read.";

    private readonly AppDbContext _db;
    private readonly IFileStorage _fileStorage;
    private readonly ITextExtractor _textExtractor;
    private readonly IDocumentChunkingService _documentChunkingService;
    private readonly DocumentStorageOptions _options;
    private readonly ILogger<DocumentService> _logger;

    public DocumentService(
        AppDbContext db,
        IFileStorage fileStorage,
        ITextExtractor textExtractor,
        IDocumentChunkingService documentChunkingService,
        IOptions<DocumentStorageOptions> options,
        ILogger<DocumentService> logger)
    {
        _db = db;
        _fileStorage = fileStorage;
        _textExtractor = textExtractor;
        _documentChunkingService = documentChunkingService;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<UploadResultDto> UploadAsync(
        Stream content,
        string originalFileName,
        long fileSizeBytes,
        CancellationToken cancellationToken = default)
    {
        var safeOriginalFileName = Path.GetFileName(originalFileName);

        var validationError = DocumentValidator.Validate(safeOriginalFileName, fileSizeBytes, _options);
        if (validationError is not null)
        {
            throw new DocumentValidationException(validationError);
        }

        var extension = Path.GetExtension(safeOriginalFileName).ToLowerInvariant();
        var id = Guid.NewGuid();
        var storedFileName = $"{id}{extension}";

        var document = new Document
        {
            Id = id,
            OriginalFileName = safeOriginalFileName,
            StoredFileName = storedFileName,
            ContentType = ResolveContentType(extension),
            Extension = extension,
            FileSizeBytes = fileSizeBytes,
            Status = DocumentStatus.Uploaded,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        document.StoragePath = await _fileStorage.SaveAsync(storedFileName, content, cancellationToken);

        try
        {
            _db.Documents.Add(document);
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            _fileStorage.Delete(document.StoragePath);
            throw;
        }

        document.Status = DocumentStatus.Processing;
        document.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        try
        {
            var absolutePath = _fileStorage.GetFullPath(document.StoragePath);
            var extractedText = await _textExtractor.ExtractAsync(absolutePath, extension, cancellationToken);

            if (string.IsNullOrWhiteSpace(extractedText))
            {
                document.Status = DocumentStatus.Failed;
                document.ErrorMessage = NoTextMessage;
            }
            else
            {
                _db.DocumentContents.Add(new DocumentContent
                {
                    DocumentId = document.Id,
                    ExtractedText = extractedText,
                    CreatedAtUtc = DateTimeOffset.UtcNow
                });

                document.Status = DocumentStatus.Processed;
                document.ProcessedAtUtc = DateTimeOffset.UtcNow;
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Text extraction failed for document {DocumentId}", document.Id);

            document.Status = DocumentStatus.Failed;
            document.ErrorMessage = ExtractionFailedMessage;
        }

        document.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        if (document.Status == DocumentStatus.Processed)
        {
            await _documentChunkingService.RebuildChunksAsync(document.Id, cancellationToken);
        }

        return new UploadResultDto(
            document.Id,
            document.OriginalFileName,
            document.Status.ToString(),
            document.ErrorMessage,
            document.CreatedAtUtc,
            document.ProcessedAtUtc);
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

        var extractedText = await _db.DocumentContents
            .AsNoTracking()
            .Where(content => content.DocumentId == id)
            .Select(content => content.ExtractedText)
            .FirstOrDefaultAsync(cancellationToken);

        return new DocumentContentDto(
            document.Id,
            document.OriginalFileName,
            document.Status.ToString(),
            document.ErrorMessage,
            extractedText);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var document = await _db.Documents.FirstOrDefaultAsync(
            document => document.Id == id,
            cancellationToken);

        if (document is null)
        {
            return false;
        }

        _db.Documents.Remove(document);
        await _db.SaveChangesAsync(cancellationToken);

        try
        {
            _fileStorage.Delete(document.StoragePath);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Could not delete stored file for document {DocumentId}", document.Id);
        }

        return true;
    }

    private static DocumentSummaryDto ToSummary(Document document)
    {
        return new DocumentSummaryDto(
            document.Id,
            document.OriginalFileName,
            document.ContentType,
            document.Extension,
            document.FileSizeBytes,
            document.Status.ToString(),
            document.ErrorMessage,
            document.CreatedAtUtc,
            document.UpdatedAtUtc,
            document.ProcessedAtUtc);
    }

    private static string ResolveContentType(string extension)
    {
        return extension.ToLowerInvariant() switch
        {
            ".txt" => "text/plain",
            ".md" => "text/markdown",
            ".pdf" => "application/pdf",
            _ => "application/octet-stream"
        };
    }
}
