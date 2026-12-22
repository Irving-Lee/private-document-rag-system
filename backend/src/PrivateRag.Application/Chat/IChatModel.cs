namespace PrivateRag.Application.Chat;

/// <summary>One prompt message. Roles follow the OpenAI/Ollama convention.</summary>
public sealed record ChatMessage(string Role, string Content)
{
    public static ChatMessage System(string content) => new(ChatRoles.System, content);

    public static ChatMessage User(string content) => new(ChatRoles.User, content);
}

public static class ChatRoles
{
    public const string System = "system";
    public const string User = "user";
    public const string Assistant = "assistant";
}

/// <summary>
/// A local language model that writes answers (ADR-0003, ADR-0010). Implementations must
/// never log prompt or answer text.
/// </summary>
public interface IChatModel
{
    string ModelId { get; }

    /// <summary>
    /// The whole answer at once. Throws <see cref="ChatUnavailableException"/> on failure.
    /// <paramref name="temperature"/> overrides <c>Chat:Temperature</c> for one call (0 for query rewriting).
    /// </summary>
    Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default, double? temperature = null);

    /// <summary>Answer pieces as they are generated; completes after the last piece.</summary>
    IAsyncEnumerable<string> StreamAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default);

    /// <summary>A cheap request that answers true when the provider is up (no prompt text).</summary>
    Task<bool> CheckHealthAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// The answer model is disabled, unreachable or failed. The API maps it to 503. Messages
/// must never contain document text.
/// </summary>
public sealed class ChatUnavailableException : Exception
{
    public ChatUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }

    /// <summary>True when the failure looks temporary (network, timeout, 429, 5xx).</summary>
    public bool IsTransient { get; init; }
}
