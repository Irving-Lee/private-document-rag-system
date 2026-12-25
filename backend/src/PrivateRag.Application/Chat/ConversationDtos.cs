namespace PrivateRag.Application.Chat;

public sealed record ConversationSummaryDto(
    Guid Id,
    string Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int MessageCount);

/// <param name="SearchQuery">User messages: the query search actually used (rewritten for follow-ups).</param>
/// <param name="Sources">Assistant messages: the cited sources of this answer.</param>
public sealed record ConversationMessageDto(
    Guid Id,
    string Role,
    string Content,
    string? SearchQuery,
    bool Found,
    string? Model,
    long? TookMs,
    DateTimeOffset CreatedAt,
    IReadOnlyList<AnswerSourceDto> Sources,
    // Phase 12: the advice note for the cited Medical, Tax, Contract or Lease sources, or null.
    string? Advice);

public sealed record ConversationDto(
    Guid Id,
    string Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<ConversationMessageDto> Messages);

/// <param name="Notice">Search notice for this answer (keyword-only fallback, or "no results").</param>
public sealed record ConversationAnswerDto(
    Guid ConversationId,
    string Title,
    string? Notice,
    ConversationMessageDto Question,
    ConversationMessageDto Answer,
    bool ProcessedLocally,
    // Phase 12: confidence of this live answer; history messages do not store it.
    string Confidence);

/// <summary>Server-sent events of <c>POST /api/conversations/{id}/stream</c>.</summary>
public abstract record ConversationStreamEvent
{
    /// <summary>The query search used, sent before the model starts (ADR-0011, D2).</summary>
    public sealed record Meta(string SearchQuery, bool Rewritten, bool Fallback) : ConversationStreamEvent;

    public sealed record Delta(string Text) : ConversationStreamEvent;

    public sealed record Done(ConversationAnswerDto Response) : ConversationStreamEvent;

    public sealed record Error(string Message) : ConversationStreamEvent;
}

/// <summary>Unknown conversation id: the API answers 404.</summary>
public sealed class ConversationNotFoundException : Exception
{
    public ConversationNotFoundException(Guid id)
        : base($"Conversation {id} does not exist.")
    {
    }
}

/// <summary>The conversation reached <c>Chat:MaxMessagesPerConversation</c>: the API answers 409.</summary>
public sealed class ConversationFullException : Exception
{
    public ConversationFullException(int limit)
        : base($"This conversation has {limit} messages, the maximum. Start a new conversation.")
    {
    }
}
