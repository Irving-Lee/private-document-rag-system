namespace PrivateRag.TestSupport;

using PrivateRag.Application.Chat;
using PrivateRag.Application.Search;
using PrivateRag.Domain.Entities;

/// <summary>In-memory <see cref="IConversationStore"/> with the same rules as the PostgreSQL store.</summary>
public sealed class FakeConversationStore : IConversationStore
{
    private readonly Dictionary<Guid, Conversation> _conversations = [];

    public IReadOnlyCollection<Conversation> Conversations => _conversations.Values;

    public Task<IReadOnlyList<ConversationSummaryDto>> ListAsync(int take, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ConversationSummaryDto>>(_conversations.Values
            .OrderByDescending(c => c.UpdatedAt)
            .Take(take)
            .Select(c => new ConversationSummaryDto(c.Id, c.Title, c.CreatedAt, c.UpdatedAt, c.Messages.Count))
            .ToList());

    public Task<Conversation?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_conversations.TryGetValue(id, out var conversation) ? conversation : null);

    public Task<Conversation> CreateAsync(string title, CancellationToken cancellationToken = default)
    {
        var conversation = new Conversation(Guid.NewGuid(), title, DateTimeOffset.UtcNow);
        _conversations[conversation.Id] = conversation;
        return Task.FromResult(conversation);
    }

    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_conversations.Remove(id));

    public Task<bool> AppendTurnAsync(
        Guid conversationId,
        string titleIfFirst,
        ConversationMessage question,
        ConversationMessage answer,
        CancellationToken cancellationToken = default)
    {
        if (!_conversations.TryGetValue(conversationId, out var conversation))
        {
            return Task.FromResult(false);
        }

        if (conversation.Messages.Count == 0)
        {
            conversation.Rename(titleIfFirst);
        }

        conversation.AddStoredMessage(question);
        conversation.AddStoredMessage(answer);
        conversation.Touch(DateTimeOffset.UtcNow);
        return Task.FromResult(true);
    }

    /// <summary>Seeds a conversation with stored messages (e.g. to test the message limit).</summary>
    public Conversation Seed(int messages)
    {
        var conversation = new Conversation(Guid.NewGuid(), "Seeded", DateTimeOffset.UtcNow);
        for (var i = 1; i <= messages; i++)
        {
            var role = i % 2 == 1 ? ConversationRoles.User : ConversationRoles.Assistant;
            conversation.AddStoredMessage(new ConversationMessage(Guid.NewGuid(), conversation.Id, i, role, $"message {i}", DateTimeOffset.UtcNow,
                role == ConversationRoles.User ? "query" : null));
        }

        _conversations[conversation.Id] = conversation;
        return conversation;
    }
}

/// <summary>Returns <see cref="Result"/> (or a failure) and records the calls.</summary>
public sealed class FakeQueryRewriter : IQueryRewriter
{
    public List<(IReadOnlyList<ChatMessage> History, string? PreviousSearchQuery, string FollowUp)> Calls { get; } = [];

    public Func<IReadOnlyList<ChatMessage>, string?, string, RewriteResult>? Result { get; set; }

    public Exception? FailWith { get; set; }

    public Task<RewriteResult> RewriteAsync(
        IReadOnlyList<ChatMessage> history,
        string? previousSearchQuery,
        string followUp,
        CancellationToken cancellationToken = default)
    {
        Calls.Add((history, previousSearchQuery, followUp));
        if (FailWith is not null)
        {
            throw FailWith;
        }

        return Task.FromResult(Result?.Invoke(history, previousSearchQuery, followUp) ?? RewriteResult.AsIs(followUp));
    }
}

/// <summary>Returns a fixed search response and records the requests.</summary>
public sealed class FakeSearchService : ISearchService
{
    public List<SearchRequest> Requests { get; } = [];

    public SearchResponseDto Response { get; set; } = new("hybrid", null, 1, []);

    public Task<SearchResponseDto> SearchAsync(SearchRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        return Task.FromResult(Response);
    }
}
