namespace PrivateRag.Domain.Entities;

/// <summary>
/// An embedding model whose vectors are stored in <c>chunk_embeddings</c>. The row lets
/// stored vectors be interpreted later (provider, dimensionality, normalisation).
/// </summary>
public sealed class EmbeddingModel
{
    private EmbeddingModel()
    {
    }

    public EmbeddingModel(string modelId, string provider, int dimensions, string normalization, DateTimeOffset createdAt)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            throw new ArgumentException("Model id cannot be empty.", nameof(modelId));
        }

        if (modelId.Length > 128)
        {
            throw new ArgumentException("Model id cannot exceed 128 characters.", nameof(modelId));
        }

        if (string.IsNullOrWhiteSpace(provider))
        {
            throw new ArgumentException("Provider cannot be empty.", nameof(provider));
        }

        if (provider.Length > 64)
        {
            throw new ArgumentException("Provider cannot exceed 64 characters.", nameof(provider));
        }

        if (dimensions < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(dimensions), "Dimensions must be positive.");
        }

        if (string.IsNullOrWhiteSpace(normalization))
        {
            throw new ArgumentException("Normalization cannot be empty.", nameof(normalization));
        }

        if (normalization.Length > 32)
        {
            throw new ArgumentException("Normalization cannot exceed 32 characters.", nameof(normalization));
        }

        ModelId = modelId;
        Provider = provider;
        Dimensions = dimensions;
        Normalization = normalization;
        CreatedAt = createdAt;
    }

    public string ModelId { get; private set; } = string.Empty;

    /// <summary>Embedding provider, for example <c>ollama</c> or <c>gemini</c>.</summary>
    public string Provider { get; private set; } = string.Empty;

    public int Dimensions { get; private set; }

    /// <summary>Vector normalisation applied by the provider, for example <c>l2</c> or <c>none</c>.</summary>
    public string Normalization { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }
}
