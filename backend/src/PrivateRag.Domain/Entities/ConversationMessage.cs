namespace PrivateRag.Domain.Entities;

public static class ConversationRoles
{
    public const string User = "user";
    public const string Assistant = "assistant";
}

/// <summary>
/// One turn of a <see cref="Conversation"/>. A user message keeps the search query that was
/// actually used (the rewritten standalone question for follow-ups); an assistant message keeps
/// the verified sources as JSON (<c>[{"number":1,...}]</c>) so citations stay checkable.
/// </summary>
public sealed class ConversationMessage
{
    private ConversationMessage()
    {
    }

    public ConversationMessage(
        Guid id,
        Guid conversationId,
        int position,
        string role,
        string content,
        DateTimeOffset createdAt,
        string? searchQuery = null,
        bool found = false,
        string? model = null,
        long? tookMs = null,
        string sourcesJson = "[]")
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Message id cannot be empty.", nameof(id));
        }

        if (position < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(position), "Position must be 1 or greater.");
        }

        if (role is not (ConversationRoles.User or ConversationRoles.Assistant))
        {
            throw new ArgumentException($"Unknown role '{role}'.", nameof(role));
        }

        ArgumentNullException.ThrowIfNull(content);

        Id = id;
        ConversationId = conversationId;
        Position = position;
        Role = role;
        Content = content;
        CreatedAt = createdAt;
        SearchQuery = searchQuery;
        Found = found;
        Model = model;
        TookMs = tookMs;
        SourcesJson = sourcesJson;
    }

    public Guid Id { get; private set; }

    public Guid ConversationId { get; private set; }

    public int Position { get; private set; }

    public string Role { get; private set; } = ConversationRoles.User;

    public string Content { get; private set; } = string.Empty;

    /// <summary>User messages: the query sent to search (rewritten for follow-ups).</summary>
    public string? SearchQuery { get; private set; }

    /// <summary>Assistant messages: whether the answer is grounded in sources.</summary>
    public bool Found { get; private set; }

    public string? Model { get; private set; }

    public long? TookMs { get; private set; }

    /// <summary>Assistant messages: cited sources, JSON array (jsonb column).</summary>
    public string SourcesJson { get; private set; } = "[]";

    public DateTimeOffset CreatedAt { get; private set; }

    public Conversation Conversation { get; private set; } = null!;

    public bool IsUser => Role == ConversationRoles.User;

    /// <summary>Rewrites the cited sources, e.g. after a cited document was deleted (FR-7).</summary>
    public void ReplaceSources(string sourcesJson)
    {
        ArgumentNullException.ThrowIfNull(sourcesJson);
        SourcesJson = sourcesJson;
    }
}
