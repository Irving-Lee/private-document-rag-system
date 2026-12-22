namespace PrivateRag.Application.Chat;

/// <summary>Bound from the "Chat" configuration section (ADR-0010).</summary>
public sealed class ChatOptions
{
    public const string SectionName = "Chat";

    public const string DefaultEndpoint = "http://localhost:11434";
    public const string DefaultModel = "qwen2.5:7b-instruct";

    /// <summary>Answer generation is off by default: <c>POST /api/ask</c> then answers 503.</summary>
    public bool Enabled { get; set; }

    public string Model { get; set; } = DefaultModel;

    public string? Endpoint { get; set; }

    /// <summary>Local models are slow on CPU; the first answer can load the model into memory.</summary>
    public int TimeoutSeconds { get; set; } = 300;

    /// <summary>Retries after the first attempt for transient failures (non-streaming only).</summary>
    public int MaxRetries { get; set; } = 2;

    /// <summary>Ollama only: unload the model after this idle time (<c>keep_alive</c>).</summary>
    public string? KeepAlive { get; set; } = "10m";

    public double Temperature { get; set; } = 0.2;

    /// <summary>How many hybrid-search results are offered to the model.</summary>
    public int ContextTop { get; set; } = 8;

    /// <summary>Character budget for the numbered sources in the prompt.</summary>
    public int MaxContextCharacters { get; set; } = 12000;

    public string ResolveEndpoint() => string.IsNullOrWhiteSpace(Endpoint) ? DefaultEndpoint : Endpoint.Trim().TrimEnd('/');

    public void Validate()
    {
        if (TimeoutSeconds is < 1 or > 1800)
        {
            throw new InvalidOperationException("Chat timeout must be between 1 and 1800 seconds.");
        }

        if (MaxRetries is < 0 or > 10)
        {
            throw new InvalidOperationException("Chat max retries must be between 0 and 10.");
        }

        if (Temperature is < 0 or > 2)
        {
            throw new InvalidOperationException("Chat temperature must be between 0 and 2.");
        }

        if (ContextTop is < 1 or > 20)
        {
            throw new InvalidOperationException("Chat context top must be between 1 and 20.");
        }

        if (MaxContextCharacters is < 1000 or > 100000)
        {
            throw new InvalidOperationException("Chat max context characters must be between 1000 and 100000.");
        }

        if (!Enabled)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(Model))
        {
            throw new InvalidOperationException("Chat model name is required when answer generation is enabled.");
        }

        if (!Uri.TryCreate(ResolveEndpoint(), UriKind.Absolute, out var endpoint) || endpoint.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException("Chat endpoint must be an absolute http(s) URL.");
        }
    }
}
