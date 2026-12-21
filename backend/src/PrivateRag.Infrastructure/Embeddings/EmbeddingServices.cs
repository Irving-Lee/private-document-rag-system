namespace PrivateRag.Infrastructure.Embeddings;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Documents;
using PrivateRag.Application.Embeddings;
using PrivateRag.Application.Ingestion;
using PrivateRag.Domain.Enums;
using PrivateRag.Infrastructure.Persistence;

/// <summary>Configuration plus a live reachability probe for the status card (work item 6.3).</summary>
public sealed class EmbeddingStatusService : IEmbeddingStatusService
{
    private readonly EmbeddingOptions _options;
    private readonly IServiceProvider _serviceProvider;

    public EmbeddingStatusService(IOptions<EmbeddingOptions> options, IServiceProvider serviceProvider)
    {
        _options = options.Value;
        _serviceProvider = serviceProvider;
    }

    public async Task<EmbeddingStatusDto> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return new EmbeddingStatusDto(false, _options.Provider, _options.Model, _options.Dimensions, _options.BatchSize, null, null);
        }

        var model = _serviceProvider.GetService<IEmbeddingModel>();
        var reachable = model is not null && await model.CheckHealthAsync(cancellationToken);

        return new EmbeddingStatusDto(
            true,
            _options.Provider,
            _options.Model,
            _options.Dimensions,
            _options.BatchSize,
            reachable,
            reachable
                ? null
                : $"The {_options.Provider} embedding provider is not reachable. Start it (for Ollama: ollama serve) and check that '{_options.Model}' is available.");
    }
}

/// <summary>
/// Model switch support (work item 5.5): puts every Ready or Failed document back through the
/// pipeline. Reindexed chunks reuse vectors only when the embedded text is unchanged for the
/// current model, so a new model gets a full set of vectors and the old model's rows stay.
/// </summary>
public sealed class EmbeddingReembedService : IEmbeddingReembedService
{
    private readonly AppDbContext _db;
    private readonly IIngestionQueue _queue;
    private readonly EmbeddingOptions _options;
    private readonly ILogger<EmbeddingReembedService> _logger;

    public EmbeddingReembedService(
        AppDbContext db,
        IIngestionQueue queue,
        IOptions<EmbeddingOptions> options,
        ILogger<EmbeddingReembedService> logger)
    {
        _db = db;
        _queue = queue;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<ReembedResultDto> RequestReembedAllAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            throw new DocumentConflictException(
                "Embedding is disabled. Set Embedding:Enabled=true (and start the provider) before re-embedding.");
        }

        var documents = await _db.Documents
            .Where(d => d.Status == DocumentStatus.Ready || d.Status == DocumentStatus.Failed)
            .ToListAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        foreach (var document in documents)
        {
            document.RequestReindex(now);
        }

        await _db.SaveChangesAsync(cancellationToken);

        foreach (var document in documents)
        {
            await _queue.EnqueueAsync(document.Id, cancellationToken);
        }

        _logger.LogInformation("Re-embedding requested for {Count} document(s) with model {ModelId}", documents.Count, _options.Model);
        return new ReembedResultDto(documents.Count);
    }
}
