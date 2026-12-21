namespace PrivateRag.Application.Embeddings;

/// <summary>What an input is embedded for. Asymmetric retrieval models (Gemini) embed
/// documents and queries differently; symmetric models (bge-m3) ignore it.</summary>
public enum EmbeddingPurpose
{
    Document,
    Query,
}

/// <summary>
/// A model that turns text into vectors. Implementations must return one vector per input,
/// in input order, each with exactly <see cref="Dimensions"/> finite values.
/// </summary>
public interface IEmbeddingModel
{
    /// <summary>Stored in <c>chunk_embeddings.model_id</c>, e.g. <c>bge-m3</c>.</summary>
    string ModelId { get; }

    /// <summary>Stored in <c>embedding_models.provider</c>, e.g. <c>ollama</c> or <c>gemini</c>.</summary>
    string Provider { get; }

    /// <summary>Stored in <c>embedding_models.dimensions</c>; must equal <see cref="EmbeddingVector.Dimensions"/>.</summary>
    int Dimensions { get; }

    /// <summary>Stored in <c>embedding_models.normalization</c>, e.g. <c>l2</c> or <c>none</c>.</summary>
    string Normalization { get; }

    Task<IReadOnlyList<float[]>> EmbedAsync(
        IReadOnlyList<string> inputs,
        EmbeddingPurpose purpose,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lightweight provider check for the status card: returns false instead of throwing when
    /// the provider is down. Never sends document text and never throws for provider errors.
    /// </summary>
    Task<bool> CheckHealthAsync(CancellationToken cancellationToken = default);
}
