namespace PrivateRag.Application.Ingestion;

/// <summary>
/// Hands document ids to the ingestion worker. The in-memory channel
/// implementation can be swapped for a durable queue when Vault.Worker exists.
/// </summary>
public interface IIngestionQueue
{
    ValueTask EnqueueAsync(Guid documentId, CancellationToken cancellationToken = default);

    IAsyncEnumerable<Guid> DequeueAllAsync(CancellationToken cancellationToken = default);
}

/// <summary>Runs the extraction -> chunking pipeline for one document.</summary>
public interface IDocumentProcessor
{
    Task ProcessAsync(Guid documentId, CancellationToken cancellationToken = default);
}
