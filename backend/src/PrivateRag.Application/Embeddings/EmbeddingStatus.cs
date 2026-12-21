namespace PrivateRag.Application.Embeddings;

/// <summary>
/// Embedding configuration for the UI. Never contains the API key (work item 6.3).
/// <see cref="Reachable"/> is null when embedding is disabled; otherwise whether the provider
/// answered a lightweight health request just now.
/// </summary>
public sealed record EmbeddingStatusDto(
    bool Enabled,
    string Provider,
    string Model,
    int Dimensions,
    int BatchSize,
    bool? Reachable,
    string? Message);

public interface IEmbeddingStatusService
{
    Task<EmbeddingStatusDto> GetStatusAsync(CancellationToken cancellationToken = default);
}

/// <summary>Queued every document that can be re-embedded (model switch, work item 5.5).</summary>
public sealed record ReembedResultDto(int Queued);

public interface IEmbeddingReembedService
{
    /// <summary>Throws <see cref="Documents.DocumentConflictException"/> when embedding is disabled.</summary>
    Task<ReembedResultDto> RequestReembedAllAsync(CancellationToken cancellationToken = default);
}
