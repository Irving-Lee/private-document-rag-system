namespace PrivateRag.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PrivateRag.Application.Chat;

/// <summary>
/// Phase 7 end to end (ADR-0011): real PostgreSQL conversation store, real hybrid search and the
/// real <c>LlmQueryRewriter</c> in front of the fixture's <see cref="PrivateRag.TestSupport.FakeChatModel"/>.
/// The fake detects the rewrite prompt ("Standalone question:") and answers follow-ups with a
/// standalone question, like the real model would.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ConversationsApiTests
{
    private const string LeaseText =
        "# Lease Agreement\n\n## Clause 2. Rent\n\nMonthly rent is 1,450 euro excluding utilities, due on the first day of each month.\n\n" +
        "## Clause 4. Pets\n\nNo pets are allowed in the apartment.\n\n";

    private readonly ApiFixture _fixture;

    public ConversationsApiTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    private static string UniqueTag() => "c" + Guid.NewGuid().ToString("N")[..12];

    private static bool IsRewrite(IReadOnlyList<ChatMessage> prompt) =>
        prompt[0].Content.Contains("rewrite a follow-up", StringComparison.Ordinal);

    private static async Task<Guid> CreateAsync(HttpClient client)
    {
        var response = await client.PostAsync("/api/conversations", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task UploadReadyAsync(HttpClient client, string tag)
    {
        var response = await TestApi.UploadAsync(client, "lease.md", LeaseText + $"\nReference: {tag}.\n", [("tags", tag), ("docType", "Lease")]);
        response.EnsureSuccessStatusCode();
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await TestApi.WaitForStatusAsync(client, id, "Ready");
    }

    [Fact]
    public async Task Follow_up_is_rewritten_and_finds_the_rent_clause_then_persists()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var tag = UniqueTag();
        await UploadReadyAsync(client, tag);
        _fixture.Chat.Answer = prompt => IsRewrite(prompt) ? "When is the monthly rent due?" : "The rent is 1,450 euro, due on the first of each month [1].";

        var id = await CreateAsync(client);
        var first = await client.PostAsJsonAsync($"/api/conversations/{id}/ask", new { question = "What is the monthly rent?", tags = new[] { tag } });
        first.EnsureSuccessStatusCode();
        var second = await client.PostAsJsonAsync($"/api/conversations/{id}/stream", new { question = "And when is it due?", tags = new[] { tag } });
        var text = await second.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Contains("\"rewritten\":true", text);
        Assert.Contains("\"searchQuery\":\"When is the monthly rent due?\"", text);
        Assert.Contains("event: done", text);

        var conversation = await client.GetFromJsonAsync<JsonElement>($"/api/conversations/{id}");
        Assert.Equal("What is the monthly rent?", conversation.GetProperty("title").GetString());
        var messages = conversation.GetProperty("messages").EnumerateArray().ToArray();
        Assert.Equal(4, messages.Length);
        Assert.Equal("When is the monthly rent due?", messages[2].GetProperty("searchQuery").GetString());
        Assert.True(messages[3].GetProperty("found").GetBoolean());
        Assert.Contains("1,450", messages[3].GetProperty("content").GetString());
        Assert.Contains(messages[3].GetProperty("sources").EnumerateArray(), s => s.GetProperty("text").GetString()!.Contains("1,450"));
    }

    [Fact]
    public async Task Bad_rewrite_falls_back_to_a_joined_query_and_still_answers()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var tag = UniqueTag();
        await UploadReadyAsync(client, tag);
        // The rewriter echoes the follow-up: the strict validation rejects it and the fallback joins
        // the previous question, which still contains "rent".
        _fixture.Chat.Answer = prompt => IsRewrite(prompt) ? prompt[1].Content.Split("Last message: ")[^1].Split("\n")[0] : "Due on the first of each month [1].";

        var id = await CreateAsync(client);
        (await client.PostAsJsonAsync($"/api/conversations/{id}/ask", new { question = "What is the monthly rent?", tags = new[] { tag } })).EnsureSuccessStatusCode();
        var second = await client.PostAsJsonAsync($"/api/conversations/{id}/ask", new { question = "And when is it due?", tags = new[] { tag } });
        second.EnsureSuccessStatusCode();
        var body = await second.Content.ReadFromJsonAsync<JsonElement>();

        Assert.True(body.GetProperty("answer").GetProperty("found").GetBoolean());
        var query = body.GetProperty("question").GetProperty("searchQuery").GetString();
        Assert.StartsWith("And when is it due? What is the monthly rent?", query);
        Assert.Contains(body.GetProperty("answer").GetProperty("sources").EnumerateArray(), s => s.GetProperty("text").GetString()!.Contains("1,450"));
    }

    [Fact]
    public async Task Delete_removes_the_conversation_and_its_messages()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var id = await CreateAsync(client);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/conversations/{id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/conversations/{id}")).StatusCode);
        using var scope = _fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PrivateRag.Infrastructure.Persistence.AppDbContext>();
        Assert.False(await db.ConversationMessages.AnyAsync(m => m.ConversationId == id));
    }
}
