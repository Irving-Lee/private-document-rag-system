namespace PrivateRag.Infrastructure.Ingestion;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Chunks;
using PrivateRag.Application.Embeddings;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.Ingestion;
using PrivateRag.Application.Ocr;
using PrivateRag.Application.Privacy;
using PrivateRag.Domain.Entities;
using PrivateRag.Infrastructure.Embeddings;
using PrivateRag.Infrastructure.Persistence;
using PrivateRag.Infrastructure.TextExtraction;

/// <summary>
/// Extraction, chunking and (when embedding is enabled) embedding for one document
/// (work items 5.1–5.4). Safe to run twice for the same id: a non-transient document is
/// skipped, and a re-run clears any partial pages/chunks before rebuilding them.
/// </summary>
public sealed class DocumentProcessor : IDocumentProcessor
{
    internal const string NoTextMessageOcrDisabled =
        "No extractable text was found in this document. Scanned files and images need OCR: enable Ocr:Enabled (requires Tesseract, see docs/setup.md) and reindex.";

    internal const string NoTextMessageOcrEnabled =
        "No text was found in this document, even with OCR. The file may be blank or unreadable.";

    internal const string OcrUnavailableMessage =
        "OCR is not available: install Tesseract and add it to PATH (or set Ocr:ExecutablePath, see docs/setup.md), then reindex.";

    internal const string OcrTimeoutMessage =
        "OCR did not finish in time. Increase Ocr:TimeoutSecondsPerPage or upload a smaller file, then reindex.";

    internal const string ProcessingFailedMessage =
        "Processing failed. The file was stored and can be reindexed once the problem is fixed.";

    internal const string EncryptedMessage =
        "The document is password-protected. Remove the password and upload it again.";

    internal const string CorruptMessage =
        "The file could not be read: it is damaged or not a valid PDF or Word document (.docx). Save it again from the program that created it and upload the new copy.";

    private readonly AppDbContext _db;
    private readonly IFileStorage _fileStorage;
    private readonly ITextExtractor _textExtractor;
    private readonly ITextChunker _textChunker;
    private readonly ChunkingOptions _chunkingOptions;
    private readonly OcrOptions _ocrOptions;
    private readonly ChunkEmbeddingPipeline? _embeddingPipeline;
    private readonly PrivacyOptions _privacyOptions;
    private readonly ILogger<DocumentProcessor> _logger;

    public DocumentProcessor(
        AppDbContext db,
        IFileStorage fileStorage,
        ITextExtractor textExtractor,
        ITextChunker textChunker,
        IOptions<ChunkingOptions> chunkingOptions,
        IOptions<OcrOptions> ocrOptions,
        IOptions<PrivacyOptions> privacyOptions,
        IServiceProvider serviceProvider,
        ILogger<DocumentProcessor> logger)
    {
        _db = db;
        _fileStorage = fileStorage;
        _textExtractor = textExtractor;
        _textChunker = textChunker;
        _chunkingOptions = chunkingOptions.Value;
        _chunkingOptions.Validate();
        _ocrOptions = ocrOptions.Value;
        _ocrOptions.Validate();
        _privacyOptions = privacyOptions.Value;
        _privacyOptions.Validate();
        // Registered only when Embedding:Enabled is true.
        _embeddingPipeline = serviceProvider.GetService<ChunkEmbeddingPipeline>();
        _logger = logger;
    }

    /// <summary>
    /// The extractors read from a path, so the (possibly encrypted) stored file is decrypted to a
    /// private temporary file that is deleted afterwards (ADR-0006). A legacy plaintext file is
    /// encrypted in place once it has been read (reindex upgrades it).
    /// </summary>
    private async Task<IReadOnlyList<ExtractedPage>> ExtractStoredFileAsync(Document document, CancellationToken cancellationToken)
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"privaterag-{Guid.NewGuid():N}{document.Extension}");

        try
        {
            var tempOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
            {
                // The shared temp directory: the plaintext copy must not be readable by other users (ADR-0006).
                tempOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            await using (var stored = await _fileStorage.OpenReadAsync(document.StoredFileName, cancellationToken))
            await using (var temp = new FileStream(tempPath, tempOptions))
            {
                await stored.CopyToAsync(temp, cancellationToken);
            }

            var pages = await _textExtractor.ExtractAsync(tempPath, document.Extension, cancellationToken);

            if (await _fileStorage.EnsureEncryptedAsync(document.StoredFileName, cancellationToken) == EncryptionRewriteResult.Rewritten)
            {
                _logger.LogInformation("Encrypted stored file of document {DocumentId} (legacy plaintext)", document.Id);
            }

            return pages;
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    internal static string EmbeddingFailedMessage(EmbeddingProviderException exception, string provider) =>
        exception.IsTransient
            ? $"The embedding provider ({provider}) is unreachable or overloaded. The chunks were kept; reindex once it is running."
            : $"Embedding failed: {exception.Message}";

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
            // Unchanged chunks keep their vectors on reindex, so read them before the old
            // chunks are replaced (deleting chunks cascades to their embeddings).
            var reusable = _embeddingPipeline is null
                ? null
                : await _embeddingPipeline.LoadReusableVectorsAsync(document.Id, document.Chunks.ToList(), cancellationToken);

            ClearDerivedData(document);
            document.StartExtraction(DateTimeOffset.UtcNow);
            await _db.SaveChangesAsync(cancellationToken);

            var pages = await ExtractStoredFileAsync(document, cancellationToken);

            // Invisible format characters (zero-width, bidi overrides, BOM) are dropped before the
            // text is stored, chunked and embedded, so they cannot hide instructions from the reader.
            var hiddenRemoved = 0;
            pages = pages
                .Select(page =>
                {
                    var (text, removed) = HiddenText.Strip(page.Text);
                    hiddenRemoved += removed;
                    return removed == 0 ? page : page with { Text = text };
                })
                .ToList();
            if (hiddenRemoved > 0)
            {
                _logger.LogInformation(
                    "Removed {HiddenCharacters} hidden formatting characters from document {DocumentId}", hiddenRemoved, document.Id);
            }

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
                document.MarkFailed(_ocrOptions.Enabled ? NoTextMessageOcrEnabled : NoTextMessageOcrDisabled, DateTimeOffset.UtcNow);
                await _db.SaveChangesAsync(cancellationToken);
                return;
            }

            // Low OCR confidence is a warning, not a failure (ADR-0013, D6).
            document.SetWarning(
                HiddenText.Combine(
                    OcrWarning.Build(pages, _ocrOptions.LowConfidenceThreshold),
                    hiddenRemoved > 0 ? HiddenText.BuildWarning(hiddenRemoved) : null),
                DateTimeOffset.UtcNow);

            document.StartChunking(DateTimeOffset.UtcNow);
            var truncated = BuildChunks(document, pages);
            if (truncated)
            {
                // Vault §6.2 "very large files": cap the chunk count and report (ADR-0018).
                _logger.LogInformation(
                    "Document {DocumentId}: chunk cap of {MaxChunks} reached; the rest of the text is not indexed",
                    document.Id,
                    _chunkingOptions.MaxChunksPerDocument);
                document.SetWarning(
                    HiddenText.Combine(document.Warning, ChunkCapWarning(_chunkingOptions.MaxChunksPerDocument)),
                    DateTimeOffset.UtcNow);
            }

            if (_embeddingPipeline is null)
            {
                document.MarkReady(pages.Count, document.Chunks.Count, embeddingModelId: null, DateTimeOffset.UtcNow);
                await _db.SaveChangesAsync(cancellationToken);

                _logger.LogInformation(
                    "Ingested document {DocumentId}: {PageCount} pages, {ChunkCount} chunks (embedding disabled)",
                    document.Id,
                    document.PageCount,
                    document.Chunks.Count);
                return;
            }

            // Chunks need their ids in the database before vectors can reference them.
            if (_embeddingPipeline.IsCloud && !PrivacyPolicy.MaySendToCloud(_privacyOptions.Mode, document.DocType, document.CloudAllowed))
            {
                // Privacy first (ADR-0015): no cloud vectors without consent; the document is keyword-searchable.
                document.MarkReady(pages.Count, document.Chunks.Count, embeddingModelId: null, DateTimeOffset.UtcNow);
                await _db.SaveChangesAsync(cancellationToken);

                _logger.LogInformation(
                    "Ingested document {DocumentId}: {PageCount} pages, {ChunkCount} chunks; cloud embedding skipped (privacy)",
                    document.Id,
                    document.PageCount,
                    document.Chunks.Count);
                return;
            }

            await _db.SaveChangesAsync(cancellationToken);

            document.StartEmbedding(DateTimeOffset.UtcNow);
            var pending = document.Chunks
                .OrderBy(chunk => chunk.ChunkIndex)
                .Select(chunk => new PendingChunk(
                    chunk,
                    reusable!.TryGetValue(chunk.EmbeddedTextHash!, out var vector) ? vector : null))
                .ToList();

            var reused = pending.Count(chunk => chunk.ReusedVector is not null);
            document.ReportEmbeddingProgress(pending.Count, reused, DateTimeOffset.UtcNow);
            await _db.SaveChangesAsync(cancellationToken);

            await _embeddingPipeline.EmbedAsync(
                pending,
                async (done, total) =>
                {
                    document.ReportEmbeddingProgress(total, done, DateTimeOffset.UtcNow);
                    await _db.SaveChangesAsync(cancellationToken);
                },
                cancellationToken);

            document.MarkReady(pages.Count, document.Chunks.Count, _embeddingPipeline.ModelId, DateTimeOffset.UtcNow);
            await _db.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Ingested document {DocumentId}: {PageCount} pages, {ChunkCount} chunks, {EmbeddedCount} embedded with {ModelId} ({ReusedCount} reused)",
                document.Id,
                document.PageCount,
                document.Chunks.Count,
                document.EmbeddedChunkCount,
                document.EmbeddingModelId,
                reused);
        }
        catch (OcrUnavailableException exception)
        {
            // Fixable by the user (install Tesseract); the file is kept and can be reindexed.
            _logger.LogWarning(exception, "OCR is unavailable for document {DocumentId}", documentId);
            await FailAsync(document, quarantine: null, OcrUnavailableMessage, cancellationToken);
        }
        catch (OcrTimeoutException exception)
        {
            _logger.LogWarning(exception, "OCR timed out for document {DocumentId}", documentId);
            await FailAsync(document, quarantine: null, OcrTimeoutMessage, cancellationToken);
        }
        catch (OcrLimitException exception)
        {
            _logger.LogWarning(exception, "Document {DocumentId} needs OCR on more pages than allowed", documentId);
            await FailAsync(document, quarantine: null, exception.Message, cancellationToken);
        }
        catch (EncryptedDocumentException exception)
        {
            _logger.LogWarning(exception, "Document {DocumentId} is password-protected", documentId);
            await FailAsync(document, quarantine: EncryptedMessage, cancellationToken);
        }
        catch (CorruptDocumentException exception)
        {
            // Vault §5.2: an unreadable file is quarantined (terminal); the file is kept so the user can
            // replace it and upload the fixed copy (a reindex would fail again, Phase 13, ADR-0017).
            _logger.LogWarning(exception, "Document {DocumentId} could not be read", documentId);
            await FailAsync(document, quarantine: CorruptMessage, cancellationToken);
        }
        catch (EmbeddingProviderException exception)
        {
            // Chunks are already saved and are kept; reindexing retries embedding.
            _logger.LogWarning(exception, "Embedding failed for document {DocumentId}", documentId);
            await FailEmbeddingAsync(document, exception);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            // The document (and with it its chunks) was deleted while vectors were written.
            _logger.LogInformation(exception, "Document {DocumentId} was removed during ingestion", documentId);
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

    internal static string ChunkCapWarning(int maxChunks) =>
        $"Only the first {maxChunks} chunks were indexed (Chunking:MaxChunksPerDocument). Split the file or raise the limit, then reindex.";

    /// <summary>Returns true when the text was longer than the per-document chunk cap.</summary>
    private bool BuildChunks(Document document, IReadOnlyList<ExtractedPage> pages)
    {
        var pageMap = PageMap.Create(pages.Select(page => page.Text).ToList());
        var now = DateTimeOffset.UtcNow;
        var title = ContextHeaderBuilder.BuildDocumentTitle(document.OriginalFileName, document.DocType.ToString());

        var cap = _chunkingOptions.MaxChunksPerDocument;
        using var chunks = _textChunker.Split(pageMap.Text, _chunkingOptions).GetEnumerator();
        while (chunks.MoveNext())
        {
            if (document.Chunks.Count >= cap)
            {
                // One more chunk exists past the cap: the file is truncated. A file that ends
                // exactly at the cap is not reported as truncated.
                return true;
            }

            var chunk = chunks.Current;
            var (pageStart, pageEnd) = pageMap.GetPageRange(chunk.Start, chunk.End);
            var header = ContextHeaderBuilder.Build(title, chunk.SectionPath);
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
                header);
            entity.RecordEmbeddedTextHash(EmbeddedText.Hash(header, chunk.Text));
            document.Chunks.Add(entity);
            _db.DocumentChunks.Entry(entity).State = EntityState.Added;
        }

        return false;
    }

    private static void ClearDerivedData(Document document)
    {
        document.Pages.Clear();
        document.Chunks.Clear();
    }

    private async Task FailEmbeddingAsync(Document document, EmbeddingProviderException exception)
    {
        document.MarkFailed(EmbeddingFailedMessage(exception, _embeddingPipeline!.Provider), DateTimeOffset.UtcNow);

        try
        {
            await _db.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateConcurrencyException concurrencyException)
        {
            _logger.LogInformation(concurrencyException, "Document {DocumentId} was removed while recording an embedding failure", document.Id);
        }
    }

    private async Task FailAsync(Document document, string? quarantine, CancellationToken cancellationToken)
        => await FailAsync(document, quarantine, ProcessingFailedMessage, cancellationToken);

    private async Task FailAsync(Document document, string? quarantine, string message, CancellationToken cancellationToken)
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
            document.MarkFailed(message, DateTimeOffset.UtcNow);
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
