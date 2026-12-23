namespace PrivateRag.Application.Tests;

using System.Text.Json;
using PrivateRag.Application.Chat;
using PrivateRag.Domain.Entities;

/// <summary>Complete deletion (Vault FR-7): conversations and audit records forget a deleted document.</summary>
public sealed class DeletionScrubTests
{
    private static string Sources(Guid doc, int number, string text) =>
        JsonSerializer.Serialize(new[] { new { number, chunkId = Guid.NewGuid(), documentId = doc, documentName = "x.txt", text } });

    [Fact]
    public void RemoveDocument_DropsTheSourceAndRenumbers()
    {
        var keep = Guid.NewGuid();
        var drop = Guid.NewGuid();
        var json = "[" +
            JsonSerializer.Serialize(new { number = 1, chunkId = Guid.NewGuid(), documentId = keep, text = "a" }) + "," +
            JsonSerializer.Serialize(new { number = 2, chunkId = Guid.NewGuid(), documentId = drop, text = "secret" }) + "," +
            JsonSerializer.Serialize(new { number = 3, chunkId = Guid.NewGuid(), documentId = keep, text = "b" }) + "]";

        var result = ConversationSourceScrubber.RemoveDocument(json, drop);

        Assert.NotNull(result);
        Assert.DoesNotContain("secret", result);
        Assert.DoesNotContain(drop.ToString(), result);
        using var doc = JsonDocument.Parse(result);
        Assert.Equal(2, doc.RootElement.GetArrayLength());
        Assert.Equal([1, 2], doc.RootElement.EnumerateArray().Select(e => e.GetProperty("number").GetInt32()));
    }

    [Fact]
    public void RemoveDocument_LeavesOtherConversationsAlone()
    {
        var json = Sources(Guid.NewGuid(), 1, "a");
        Assert.Null(ConversationSourceScrubber.RemoveDocument(json, Guid.NewGuid()));
    }

    [Fact]
    public void RemoveDocument_HandlesEmptyAndInvalidJson()
    {
        Assert.Null(ConversationSourceScrubber.RemoveDocument("[]", Guid.NewGuid()));
        Assert.Null(ConversationSourceScrubber.RemoveDocument("", Guid.NewGuid()));
        var id = Guid.NewGuid();
        Assert.Null(ConversationSourceScrubber.RemoveDocument("{bad " + id, id));
    }

    [Fact]
    public void QueryAudit_RemoveDocument_ForgetsChunksAndLink()
    {
        var deleted = Guid.NewGuid();
        var kept = Guid.NewGuid();
        var deletedChunk = Guid.NewGuid();
        var keptChunk = Guid.NewGuid();
        var audit = new QueryAudit(
            Guid.NewGuid(), DateTimeOffset.UtcNow, null, "q?", "{}",
            [deletedChunk, keptChunk], [deleted, kept], "m", false, "Hybrid", true);

        Assert.False(audit.RemoveDocument(deleted, [deletedChunk]));
        Assert.Equal([keptChunk], audit.RetrievedChunkIds);
        Assert.Equal([kept], audit.Documents.Select(d => d.DocumentId));

        Assert.True(audit.RemoveDocument(kept, [keptChunk]));
        Assert.Empty(audit.RetrievedChunkIds);
    }

    [Fact]
    public void QueryAudit_CapsLongQuestions()
    {
        var audit = new QueryAudit(Guid.NewGuid(), DateTimeOffset.UtcNow, null, new string('q', 10_000), "{}", [], [], "m", false, "Keyword", false);
        Assert.Equal(QueryAudit.MaxQuestionLength, audit.Question.Length);
    }
}
