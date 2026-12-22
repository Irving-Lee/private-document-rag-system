namespace PrivateRag.Domain.Entities;

/// <summary>
/// A follow-up chat conversation (Phase 7, ADR-0011). Holds the questions and the answers
/// with their verified sources; stored only in the local database.
/// </summary>
public sealed class Conversation
{
    private readonly List<ConversationMessage> _messages = [];

    private Conversation()
    {
    }

    public Conversation(Guid id, string title, DateTimeOffset createdAt)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Conversation id cannot be empty.", nameof(id));
        }

        Id = id;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
        Rename(title);
    }

    public Guid Id { get; private set; }

    /// <summary>The first question, shortened; shown in the conversation list.</summary>
    public string Title { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Ordered by <see cref="ConversationMessage.Position"/>.</summary>
    public IReadOnlyList<ConversationMessage> Messages => _messages;

    public void Rename(string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        var singleLine = string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        Title = singleLine.Length > 80 ? singleLine[..80] : singleLine;
    }

    public void Touch(DateTimeOffset at) => UpdatedAt = at;

    /// <summary>Used by stores and test doubles to append stored messages in order.</summary>
    public void AddStoredMessage(ConversationMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        _messages.Add(message);
    }
}
