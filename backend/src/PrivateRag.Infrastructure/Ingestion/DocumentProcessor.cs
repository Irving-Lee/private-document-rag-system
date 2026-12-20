namespace PrivateRag.Infrastructure.Ingestion;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Chunks;
using PrivateRag.Application.Embeddings;
using PrivateRag.Application.Ingestion;
using PrivateRag.Domain.Entities;
using PrivateRag.Infrastructure.Persistence;

/// <summary>
/// Extraction and chunking for one document. Safe to run twice for the same
/// id: a non-transient document is skipped, and a re-run clears any partial
/// pages/chunks before rebuilding them.
/// </summary>
public sealed class DocumentProcessor : IDocumentProcessor
{
    internal const string NoTextMessage =
        "No extractable text was found in this document. Scanned files need OCR, which is not available yet.";

    internal const string ProcessingFailedMessage =
        "Processing failed. The file was stored and can be reindexed once the problem is fixed.";

    internal const string EncryptedMessage =
        "The document is password-protected. Remove the password and upload it again.";

    private readonly AppDbContext _db;
    private readonly IFileStorage _fileStorage;
    private readonly ITextExtractor _textExtractor;
    private readonly ITextChunker _textChunker;
    private readonly ChunkingOptions _chunkingOptions;
    private readonly ILogger<DocumentProcessor> _logger;

    public DocumentProcessor(
        AppDbContext db,
        IFileStorage fileStorage,
        ITextExtractor textExtractor,
        ITextChunker textChunker,
        IOptions<ChunkingOptions> chunkingOptions,
        ILogger<DocumentProcessor> logger)
    {
        _db = db;
        _fileStorage = fileStorage;
        _textExtractor = textExtractor;
        _textChunker = textChunker;
        _chunkingOptions = chunkingOptions.Value;
        _chunkingOptions.Validate();
        _logger = logger;
    }

    public async Task ProcessAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        var document = await _db.Documents
            .Include(d => d.Pages)
            .Include(d => d.Chunks)
            .AsSplitQuery()
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);

        if (document is null)
        {
            _logger.LogInformation("Skipping ingestion for missing document {DocumentId}", documentId);
            return;
        }

        if (!document.IsTransient)
        {
            return;
        }

        try
        {
            ClearDerivedData(document);
            document.StartExtraction(DateTimeOffset.UtcNow);
            await _db.SaveChangesAsync(cancellationToken);

            var pages = await _textExtractor.ExtractAsync(
                _fileStorage.GetFullPath(document.StoredFileName),
                document.Extension,
                cancellationToken);

            foreach (var page in pages)
            {
                // Keys are client-generated, so entities added through a navigation
                // collection default to Modified; mark them Added explicitly.
                var entity = new DocumentPage(document.Id, page.PageNumber, page.Text, page.Method, page.OcrConfidence);
                document.Pages.Add(entity);
                _db.DocumentPages.Entry(entity).State = EntityState.Added;
            }

            if (!pages.Any(page => !string.IsNullOrWhiteSpace(page.Text)))
            {
                document.MarkFailed(NoTextMessage, DateTimeOffset.UtcNow);
                await _db.SaveChangesAsync(cancellationToken);
                return;
            }

            document.StartChunking(DateTimeOffset.UtcNow);
            BuildChunks(document, pages);
            document.MarkReady(pages.Count, DateTimeOffset.UtcNow);
            await _db.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Ingested document {DocumentId}: {PageCount} pages, {ChunkCount} chunks",
                document.Id,
                document.PageCount,
                document.Chunks.Count);
        }
        catch (EncryptedDocumentException exception)
        {
            _logger.LogWarning(exception, "Document {DocumentId} is password-protected", documentId);
            await FailAsync(document, quarantine: EncryptedMessage, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (DbUpdateConcurrencyException exception)
        {
            _logger.LogWarning(exception, "Document {DocumentId} changed or was deleted during ingestion", documentId);
        }
        catch (Exception exception)
        {
            // Log the exception type only; document text must never reach the logs.
            _logger.LogError(exception, "Processing failed for document {DocumentId}", documentId);
            await FailAsync(document, quarantine: null, CancellationToken.None);
        }
    }

    private void BuildChunks(Document document, IReadOnlyList<ExtractedPage> pages)
    {
        var pageMap = PageMap.Create(pages.Select(page => page.Text).ToList());
        var now = DateTimeOffset.UtcNow;
        var title = ContextHeaderBuilder.BuildDocumentTitle(document.OriginalFileName, document.DocType.ToString());

        foreach (var chunk in _textChunker.Split(pageMap.Text, _chunkingOptions))
        {
            var (pageStart, pageEnd) = pageMap.GetPageRange(chunk.Start, chunk.End);
            var entity = new DocumentChunk(
                document.Id,
                chunk.Index,
                chunk.Text,
                chunk.Start,
                chunk.End,
                pageStart,
                pageEnd,
                now,
                chunk.SectionPath,
                chunk.TokenCount,
                ContextHeaderBuilder.Build(title, chunk.SectionPath));
            document.Chunks.Add(entity);
            _db.DocumentChunks.Entry(entity).State = EntityState.Added;
        }
    }

    private static void ClearDerivedData(Document document)
    {
        document.Pages.Clear();
        document.Chunks.Clear();
    }

    private async Task FailAsync(Document document, string? quarantine, CancellationToken cancellationToken)
    {
        // Chunks/pages added in the failed save must not be retried; detach them.
        foreach (var entry in _db.ChangeTracker.Entries<DocumentChunk>().ToList())
        {
            if (entry.State == EntityState.Added)
            {
                entry.State = EntityState.Detached;
            }
        }

        foreach (var entry in _db.ChangeTracker.Entries<DocumentPage>().ToList())
        {
            if (entry.State == EntityState.Added)
            {
                entry.State = EntityState.Detached;
            }
        }

        document.Pages.Clear();
        document.Chunks.Clear();

        if (quarantine is null)
        {
            document.MarkFailed(ProcessingFailedMessage, DateTimeOffset.UtcNow);
        }
        else
        {
            document.Quarantine(quarantine, DateTimeOffset.UtcNow);
        }

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            // The document was deleted while failing; nothing to record.
            _logger.LogInformation(exception, "Document {DocumentId} was removed while recording failure", document.Id);
        }
    }
}
