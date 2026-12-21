namespace PrivateRag.Application.Embeddings;

/// <summary>Bound from the "Embedding" configuration section (ADR-0008, D3).</summary>
public sealed class EmbeddingOptions
{
    public const string SectionName = "Embedding";

    public const string OllamaProvider = "ollama";
    public const string GeminiProvider = "gemini";

    public const string DefaultOllamaEndpoint = "http://localhost:11434";
    public const string DefaultGeminiEndpoint = "https://generativelanguage.googleapis.com";
    public const string DefaultOllamaModel = "bge-m3";
    public const string DefaultGeminiModel = "gemini-embedding-001";

    /// <summary>Embedding is off by default: ingestion finishes at <c>Ready</c> without vectors.</summary>
    public bool Enabled { get; set; }

    public string Provider { get; set; } = OllamaProvider;

    public string Model { get; set; } = DefaultOllamaModel;

    /// <summary>Must equal <see cref="EmbeddingVector.Dimensions"/> (pgvector column and HNSW index).</summary>
    public int Dimensions { get; set; } = EmbeddingVector.Dimensions;

    /// <summary>Empty selects the provider's default endpoint.</summary>
    public string? Endpoint { get; set; }

    /// <summary>Gemini only. Keep it in user secrets or an environment variable, never in appsettings.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Maximum inputs per HTTP request.</summary>
    public int BatchSize { get; set; } = 32;

    /// <summary>Retries after the first attempt for transient failures.</summary>
    public int MaxRetries { get; set; } = 3;

    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>Ollama only: unload the model after this idle time (<c>keep_alive</c>).</summary>
    public string? KeepAlive { get; set; } = "10m";

    public bool IsOllama => string.Equals(Provider, OllamaProvider, StringComparison.OrdinalIgnoreCase);

    public bool IsGemini => string.Equals(Provider, GeminiProvider, StringComparison.OrdinalIgnoreCase);

    public string ResolveEndpoint() => string.IsNullOrWhiteSpace(Endpoint)
        ? (IsGemini ? DefaultGeminiEndpoint : DefaultOllamaEndpoint)
        : Endpoint.Trim().TrimEnd('/');

    public void Validate()
    {
        if (BatchSize is < 1 or > 256)
        {
            throw new InvalidOperationException("Embedding batch size must be between 1 and 256.");
        }

        if (MaxRetries is < 0 or > 10)
        {
            throw new InvalidOperationException("Embedding max retries must be between 0 and 10.");
        }

        if (TimeoutSeconds is < 1 or > 600)
        {
            throw new InvalidOperationException("Embedding timeout must be between 1 and 600 seconds.");
        }

        if (!Enabled)
        {
            return;
        }

        if (!IsOllama && !IsGemini)
        {
            throw new InvalidOperationException(
                $"Embedding provider '{Provider}' is not supported. Use '{OllamaProvider}' or '{GeminiProvider}'.");
        }

        if (string.IsNullOrWhiteSpace(Model))
        {
            throw new InvalidOperationException("Embedding model name is required when embedding is enabled.");
        }

        if (Dimensions != EmbeddingVector.Dimensions)
        {
            throw new InvalidOperationException(
                $"Embedding dimensions ({Dimensions}) must be {EmbeddingVector.Dimensions}: the " +
                "chunk_embeddings.embedding column is vector(1024) and its HNSW index needs a fixed size.");
        }

        if (IsGemini && string.IsNullOrWhiteSpace(ApiKey))
        {
            throw new InvalidOperationException(
                "Embedding:ApiKey is required for the gemini provider. Set it with user secrets: " +
                "dotnet user-secrets set \"Embedding:ApiKey\" \"...\".");
        }

        if (!Uri.TryCreate(ResolveEndpoint(), UriKind.Absolute, out var endpoint) || endpoint.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException("Embedding endpoint must be an absolute http(s) URL.");
        }
    }
}
