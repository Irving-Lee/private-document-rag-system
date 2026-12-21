namespace PrivateRag.Application.Embeddings;

/// <summary>
/// An embedding provider could not produce vectors: unreachable after all retries, rejected
/// the request (bad model name, bad key), or returned an unusable response. Messages must
/// never contain document text.
/// </summary>
public sealed class EmbeddingProviderException : Exception
{
    public EmbeddingProviderException(string message, bool isTransient = false, Exception? innerException = null)
        : base(message, innerException)
    {
        IsTransient = isTransient;
    }

    /// <summary>True when the failure looks temporary (network, timeout, 429, 5xx).</summary>
    public bool IsTransient { get; }
}
