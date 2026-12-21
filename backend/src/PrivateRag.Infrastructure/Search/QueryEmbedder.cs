namespace PrivateRag.Infrastructure.Search;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Embeddings;

/// <summary>
/// <see cref="IQueryEmbedder"/> over the configured <see cref="IEmbeddingModel"/> (ADR-0009,
/// D5). Provider failures become <see cref="QueryEmbeddingResult.Unavailable"/> so a search
/// degrades to keyword-only instead of failing; caller cancellation still propagates.
/// </summary>
public sealed class QueryEmbedder : IQueryEmbedder
{
    private readonly EmbeddingOptions _options;
    private readonly IServiceProvider _services;

    public QueryEmbedder(IOptions<EmbeddingOptions> options, IServiceProvider services)
    {
        _options = options.Value;
        _services = services;
    }

    public bool IsEnabled => _options.Enabled;

    public string ModelId => _options.Model;

    public async Task<QueryEmbeddingResult> TryEmbedAsync(string query, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);

        if (!_options.Enabled)
        {
            return QueryEmbeddingResult.Disabled;
        }

        var model = _services.GetService<IEmbeddingModel>();
        if (model is null)
        {
            return QueryEmbeddingResult.Unavailable;
        }

        try
        {
            var vectors = await model.EmbedAsync([query], EmbeddingPurpose.Query, cancellationToken);
            if (vectors.Count != 1 || !IsUsable(vectors[0]))
            {
                return QueryEmbeddingResult.Unavailable;
            }

            return QueryEmbeddingResult.Success(vectors[0]);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (EmbeddingProviderException)
        {
            return QueryEmbeddingResult.Unavailable;
        }
        catch (HttpRequestException)
        {
            return QueryEmbeddingResult.Unavailable;
        }
        catch (OperationCanceledException)
        {
            // HttpClient timeout, not the caller.
            return QueryEmbeddingResult.Unavailable;
        }
    }

    private static bool IsUsable(float[]? vector) =>
        vector is not null
        && vector.Length == EmbeddingVector.Dimensions
        && Array.TrueForAll(vector, float.IsFinite);
}
