namespace PrivateRag.Api.Hosting;

using Microsoft.EntityFrameworkCore;
using PrivateRag.Application.Ingestion;
using PrivateRag.Domain.Enums;
using PrivateRag.Infrastructure.Persistence;

/// <summary>
/// Consumes the ingestion queue in the API host. When Vault.Worker exists,
/// this class moves there unchanged; only the composition root changes.
/// </summary>
public sealed class IngestionWorker : BackgroundService
{
    private readonly IIngestionQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<IngestionWorker> _logger;

    public IngestionWorker(
        IIngestionQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<IngestionWorker> logger)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await ResumeInterruptedDocumentsAsync(stoppingToken);

        await foreach (var documentId in _queue.DequeueAllAsync(stoppingToken))
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<IDocumentProcessor>();
                await processor.ProcessAsync(documentId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // Never log document content; the id is enough to investigate.
                _logger.LogError(exception, "Unhandled ingestion error for document {DocumentId}", documentId);
            }
        }
    }

    /// <summary>Re-queues documents left in a transient state by a previous run.</summary>
    private async Task ResumeInterruptedDocumentsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            // IsTransient is not translatable, so the transient states are listed explicitly.
            var interrupted = await db.Documents
                .Where(d => d.Status == DocumentStatus.Uploaded
                         || d.Status == DocumentStatus.Extracting
                         || d.Status == DocumentStatus.Chunking
                         || d.Status == DocumentStatus.Embedding)
                .ToListAsync(cancellationToken);

            if (interrupted.Count == 0)
            {
                return;
            }

            var now = DateTimeOffset.UtcNow;
            foreach (var document in interrupted)
            {
                document.Resume(now);
            }

            await db.SaveChangesAsync(cancellationToken);

            foreach (var document in interrupted)
            {
                await _queue.EnqueueAsync(document.Id, cancellationToken);
            }

            _logger.LogInformation("Resumed {Count} interrupted document ingestion(s)", interrupted.Count);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(exception, "Could not resume interrupted documents; database may be unavailable.");
        }
    }
}
