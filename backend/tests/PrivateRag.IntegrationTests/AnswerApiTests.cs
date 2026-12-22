namespace PrivateRag.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PrivateRag.Application.Chat;

/// <summary>
/// Phase 6 end to end: real hybrid search (Phase 5) in front of the fixture's
/// <see cref="PrivateRag.TestSupport.FakeChatModel"/>. Every document gets a unique tag and every
/// question filters on it, because the collection shares one database.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AnswerApiTests
{
    private const string LeaseText =
        "# Lease Agreement\n\n## Clause 4 Rent\n\nThe monthly rent is 2,400 dollars (Singapore dollars), payable on the first day of each month.\n\n" +
        "## Clause 9 Pets\n\nNo pets are allowed in the premises without written consent of the landlord.\n\n";

    private readonly ApiFixture _fixture;

    public AnswerApiTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    private static string UniqueTag() => "t" + Guid.NewGuid().ToString("N")[..12];

    private static async Task<Guid> UploadReadyAsync(HttpClient client, string tag)
    {
        // Uploads with identical content are deduplicated across the shared database: make it unique.
        var text = LeaseText + $"\nReference: {tag}.\n";
        var response = await TestApi.UploadAsync(client, "lease.md", text, [("tags", tag), ("docType", "Lease")]);
        response.EnsureSuccessStatusCode();
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await TestApi.WaitForStatusAsync(client, id, "Ready");
        return id;
    }

    private static async Task<JsonElement> AskAsync(HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync("/api/ask", body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Ask_finds_the_lease_clause_and_cites_it()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var tag = UniqueTag();
        var documentId = await UploadReadyAsync(client, tag);
        var callsBefore = _fixture.Chat.CallCount;
        _fixture.Chat.Answer = prompt => prompt[1].Content.Contains("[1] lease.md", StringComparison.Ordinal)
            ? "The monthly rent is 2,400 dollars, payable on the first of each month [1]."
            : PromptBuilder.NotFoundAnswer;

        var response = await AskAsync(client, new { question = "What is the monthly rent?", tags = new[] { tag } });

        Assert.True(response.GetProperty("found").GetBoolean());
        Assert.Equal("fake-chat", response.GetProperty("model").GetString());
        Assert.Contains("2,400", response.GetProperty("answer").GetString());
        var source = response.GetProperty("sources").EnumerateArray().Single();
        Assert.Equal(1, source.GetProperty("number").GetInt32());
        Assert.Equal(documentId, source.GetProperty("documentId").GetGuid());
        Assert.Equal("lease.md", source.GetProperty("documentName").GetString());
        Assert.Contains("Lease", source.GetProperty("sectionPath").GetString());
        Assert.Contains("2,400", source.GetProperty("text").GetString());
        Assert.Equal(callsBefore + 1, _fixture.Chat.CallCount);
    }

    [Fact]
    public async Task Model_not_found_reply_has_no_sources()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var tag = UniqueTag();
        await UploadReadyAsync(client, tag);
        _fixture.Chat.Answer = _ => PromptBuilder.NotFoundAnswer;

        var response = await AskAsync(client, new { question = "What is the Wi-Fi password?", tags = new[] { tag } });

        Assert.False(response.GetProperty("found").GetBoolean());
        Assert.Empty(response.GetProperty("sources").EnumerateArray());
        Assert.Equal(AnswerService.NoResultsNotice, response.GetProperty("notice").GetString());
    }

    [Fact]
    public async Task Question_matching_nothing_does_not_call_the_model()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var callsBefore = _fixture.Chat.CallCount;

        // Filter on a tag no document has: search returns nothing.
        var response = await AskAsync(client, new { question = "What is the monthly rent?", tags = new[] { UniqueTag() } });

        Assert.False(response.GetProperty("found").GetBoolean());
        Assert.Equal(AnswerService.NoResultsNotice, response.GetProperty("notice").GetString());
        Assert.Empty(response.GetProperty("sources").EnumerateArray());
        Assert.Equal(callsBefore, _fixture.Chat.CallCount);
    }

    [Fact]
    public async Task Stream_end_to_end_emits_deltas_and_done()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var tag = UniqueTag();
        await UploadReadyAsync(client, tag);
        _fixture.Chat.Answer = _ => "No pets are allowed without the landlord's written consent [1].";

        var response = await client.PostAsJsonAsync("/api/ask/stream", new { question = "Are pets allowed?", tags = new[] { tag } });
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("event: delta", text);
        Assert.Contains("event: done", text);
        var doneLine = text.Split("\n\n").Single(b => b.StartsWith("event: done")).Split('\n')[1];
        var done = JsonDocument.Parse(doneLine["data: ".Length..]).RootElement;
        Assert.True(done.GetProperty("found").GetBoolean());
        Assert.Single(done.GetProperty("sources").EnumerateArray());
    }
}
