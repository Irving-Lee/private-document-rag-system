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

    /// <summary>Conversations: how many earlier messages (user + assistant) the answer model sees.</summary>
    public int HistoryMessages { get; set; } = 6;

    /// <summary>Conversations: character budget for those earlier messages.</summary>
    public int MaxHistoryCharacters { get; set; } = 4000;

    /// <summary>Conversations: rewrite follow-ups into standalone search questions (ADR-0011).</summary>
    public bool RewriteFollowUps { get; set; } = true;

    /// <summary>Conversations: timeout of one rewrite call; a failure falls back to a joined query.</summary>
    public int RewriteTimeoutSeconds { get; set; } = 30;

    /// <summary>Conversations: earlier messages shown to the rewriter (mainly the last turn).</summary>
    public int RewriteHistoryMessages { get; set; } = 4;

    /// <summary>Conversations: refuse more messages after this many (409).</summary>
    public int MaxMessagesPerConversation { get; set; } = 200;

    /// <summary>
    /// Phase 12: when the best vector result's cosine similarity (1 - distance) is below this value, the
    /// question is answered "no relevant passages" without calling the model. 0 disables the check;
    /// keyword-only results have no similarity and are never rejected.
    /// </summary>
    public double MinEvidenceSimilarity { get; set; } = 0.45;

    /// <summary>Confidence "high": found, at least one cited source, best similarity at or above this.</summary>
    public double HighConfidenceSimilarity { get; set; } = 0.60;

    /// <summary>Confidence "low" below this (still found); between the two thresholds it is "medium".</summary>
    public double MediumConfidenceSimilarity { get; set; } = 0.45;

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

        if (HistoryMessages is < 0 or > 40)
        {
            throw new InvalidOperationException("Chat history messages must be between 0 and 40.");
        }

        if (MaxHistoryCharacters is < 500 or > 40000)
        {
            throw new InvalidOperationException("Chat max history characters must be between 500 and 40000.");
        }

        if (RewriteTimeoutSeconds is < 1 or > 300)
        {
            throw new InvalidOperationException("Chat rewrite timeout must be between 1 and 300 seconds.");
        }

        if (RewriteHistoryMessages is < 0 or > 20)
        {
            throw new InvalidOperationException("Chat rewrite history messages must be between 0 and 20.");
        }

        if (MaxMessagesPerConversation is < 10 or > 2000)
        {
            throw new InvalidOperationException("Chat max messages per conversation must be between 10 and 2000.");
        }

        if (MinEvidenceSimilarity is < 0 or > 1)
        {
            throw new InvalidOperationException("Chat min evidence similarity must be between 0 and 1.");
        }

        if (HighConfidenceSimilarity is < 0 or > 1 || MediumConfidenceSimilarity is < 0 or > 1
            || HighConfidenceSimilarity < MediumConfidenceSimilarity)
        {
            throw new InvalidOperationException("Chat confidence similarities must be between 0 and 1, high at or above medium.");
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
