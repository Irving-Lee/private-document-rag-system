namespace PrivateRag.Infrastructure.Chat;

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PrivateRag.Application.Chat;
using PrivateRag.Domain.Entities;
using PrivateRag.Infrastructure.Persistence;

/// <summary>Conversations in the local database (ADR-0011, D1). Content is never logged.</summary>
public sealed class PostgresConversationStore : IConversationStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly AppDbContext _db;
    private readonly TimeProvider _time;

    public PostgresConversationStore(AppDbContext db, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(time);
        _db = db;
        _time = time;
    }

    public async Task<IReadOnlyList<ConversationSummaryDto>> ListAsync(int take, CancellationToken cancellationToken = default)
    {
        var rows = await _db.Conversations.AsNoTracking()
            .OrderByDescending(c => c.UpdatedAt)
            .Take(Math.Clamp(take, 1, 200))
            .Select(c => new { c.Id, c.Title, c.CreatedAt, c.UpdatedAt, Count = c.Messages.Count })
            .ToListAsync(cancellationToken);

        return rows.Select(r => new ConversationSummaryDto(r.Id, r.Title, r.CreatedAt, r.UpdatedAt, r.Count)).ToList();
    }

    public async Task<Conversation?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        await _db.Conversations.AsNoTracking()
            .Include(c => c.Messages.OrderBy(m => m.Position))
            .FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public async Task<Conversation> CreateAsync(string title, CancellationToken cancellationToken = default)
    {
        var conversation = new Conversation(Guid.NewGuid(), title, _time.GetUtcNow());
        _db.Conversations.Add(conversation);
        await _db.SaveChangesAsync(cancellationToken);
        return conversation;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var deleted = await _db.Conversations.Where(c => c.Id == id).ExecuteDeleteAsync(cancellationToken);
        return deleted > 0;
    }

    public async Task<bool> AppendTurnAsync(
        Guid conversationId,
        string titleIfFirst,
        ConversationMessage question,
        ConversationMessage answer,
        CancellationToken cancellationToken = default)
    {
        var conversation = await _db.Conversations
            .Include(c => c.Messages)
            .FirstOrDefaultAsync(c => c.Id == conversationId, cancellationToken);

        if (conversation is null)
        {
            return false;
        }

        if (conversation.Messages.Count == 0)
        {
            conversation.Rename(titleIfFirst);
        }

        _db.ConversationMessages.AddRange(question, answer);
        conversation.Touch(_time.GetUtcNow());

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Deleted or changed between the read and the write: report it instead of a 500.
            _db.ChangeTracker.Clear();
            return false;
        }

        return true;
    }

    public static string SerializeSources(IEnumerable<AnswerSourceDto> sources) => JsonSerializer.Serialize(sources, Json);

    public static IReadOnlyList<AnswerSourceDto> DeserializeSources(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<AnswerSourceDto>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
