namespace PrivateRag.Application.Embeddings;

public enum QueryEmbeddingStatus
{
    /// <summary>The query has a vector.</summary>
    Success,

    /// <summary><c>Embedding:Enabled=false</c>.</summary>
    Disabled,

    /// <summary>No model registered, or the provider failed or returned an unusable vector.</summary>
    Unavailable
}

/// <summary>Outcome of embedding a search query. <see cref="Vector"/> is set only on <see cref="QueryEmbeddingStatus.Success"/>.</summary>
public sealed record QueryEmbeddingResult(QueryEmbeddingStatus Status, float[]? Vector)
{
    public static readonly QueryEmbeddingResult Disabled = new(QueryEmbeddingStatus.Disabled, null);
    public static readonly QueryEmbeddingResult Unavailable = new(QueryEmbeddingStatus.Unavailable, null);

    public static QueryEmbeddingResult Success(float[] vector)
    {
        ArgumentNullException.ThrowIfNull(vector);
        return new QueryEmbeddingResult(QueryEmbeddingStatus.Success, vector);
    }

    public bool IsSuccess => Status == QueryEmbeddingStatus.Success;
}

/// <summary>
/// Embeds a search query with the configured model (<see cref="EmbeddingPurpose.Query"/>).
/// Never throws for provider problems: search falls back to keyword-only (ADR-0009, D5).
/// </summary>
public interface IQueryEmbedder
{
    bool IsEnabled { get; }

    /// <summary>Configured <c>Embedding:Model</c>; the vector side only uses vectors of this model.</summary>
    string ModelId { get; }

    Task<QueryEmbeddingResult> TryEmbedAsync(string query, CancellationToken cancellationToken = default);
}
