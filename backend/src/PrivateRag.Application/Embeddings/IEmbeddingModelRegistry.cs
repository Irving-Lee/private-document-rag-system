namespace PrivateRag.Application.Embeddings;

/// <summary>Keeps the <c>embedding_models</c> row for the configured model in sync.</summary>
public interface IEmbeddingModelRegistry
{
    /// <summary>
    /// Inserts the model's row on first use, or checks that the existing row matches
    /// (provider, dimensions, normalization). A mismatch throws <see cref="InvalidOperationException"/>:
    /// vectors from different models must not share a model id.
    /// </summary>
    Task EnsureRegisteredAsync(IEmbeddingModel model, CancellationToken cancellationToken = default);
}
