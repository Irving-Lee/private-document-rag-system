namespace PrivateRag.Application.Chat;

using PrivateRag.Domain.Entities;

/// <summary>Stores conversations and their turns (ADR-0011, D1). Implementation: PostgreSQL.</summary>
public interface IConversationStore
{
    /// <summary>Newest first.</summary>
    Task<IReadOnlyList<ConversationSummaryDto>> ListAsync(int take, CancellationToken cancellationToken = default);

    /// <summary>The conversation with its messages in order, or null when it does not exist.</summary>
    Task<Conversation?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Conversation> CreateAsync(string title, CancellationToken cancellationToken = default);

    /// <summary>True when a conversation was deleted.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Appends a question and its answer in one transaction, sets the title to
    /// <paramref name="titleIfFirst"/> when the conversation was empty and touches it.
    /// False when the conversation does not exist (deleted meanwhile).
    /// </summary>
    Task<bool> AppendTurnAsync(
        Guid conversationId,
        string titleIfFirst,
        ConversationMessage question,
        ConversationMessage answer,
        CancellationToken cancellationToken = default);
}
