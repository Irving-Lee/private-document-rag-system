namespace PrivateRag.Api.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Search;

/// <summary>
/// Phase 6: <c>POST /api/ask</c> and <c>POST /api/ask/stream</c>. Search and the model are stubs,
/// so no database is needed; real retrieval is covered by the integration tests.
/// </summary>
public sealed class AnswerEndpointTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed class StubSearchService : ISearchService
    {
        public IReadOnlyList<SearchResultItemDto> Results { get; set; } =
        [
            new(Guid.NewGuid(), Guid.NewGuid(), "lease.md", "Lease", ["rent"], null, 0, 2, 2, "Lease Agreement › Clause 4",
                "Clause 4 Rent\nThe monthly rent is 2,400 dollars, due on the first of each month.", "The monthly rent is 2,400 dollars",
                "hybrid", 0.9, 1, 1, 0.1, 0.8),
        ];

        public Task<SearchResponseDto> SearchAsync(SearchRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SearchResponseDto("hybrid", null, 1, Results));
    }

    private sealed class StubChatModel : IChatModel
    {
        public string ModelId => "stub-chat";

        public Exception? FailWith { get; set; }

        public Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default, double? temperature = null) =>
            FailWith is null ? Task.FromResult("The rent is 2,400 per month, due on the first [1].") : throw FailWith;

        public async IAsyncEnumerable<string> StreamAsync(
            IReadOnlyList<ChatMessage> messages,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (FailWith is not null)
            {
                throw FailWith;
            }

            foreach (var piece in new[] { "The rent is ", "2,400 per month, ", "due on the first [1]." })
            {
                await Task.Yield();
                yield return piece;
            }
        }

        public Task<bool> CheckHealthAsync(CancellationToken cancellationToken = default) => Task.FromResult(FailWith is null);
    }

    private static WebApplicationFactory<Program> Factory(
        bool chatEnabled,
        StubSearchService? search = null,
        StubChatModel? chat = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", "Host=localhost;Port=5432;Database=unused;Username=unused;Password=unused");
            builder.UseSetting("Chat:Enabled", chatEnabled ? "true" : "false");
            builder.ConfigureTestServices(services =>
            {
                if (chatEnabled)
                {
                    services.RemoveAll<IChatModel>();
                    services.AddSingleton<IChatModel>(chat ?? new StubChatModel());
                }
                if (search is not null)
                {
                    services.RemoveAll<ISearchService>();
                    services.AddSingleton<ISearchService>(search);
                }
            });
        });

    [Fact]
    public async Task Ask_returns_answer_with_citations()
    {
        using var factory = Factory(chatEnabled: true, new StubSearchService());

        var response = await factory.CreateClient().PostAsJsonAsync("/api/ask", new { question = "What is the monthly rent?" }, Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("found").GetBoolean());
        Assert.Equal("stub-chat", body.GetProperty("model").GetString());
        Assert.Equal("hybrid", body.GetProperty("searchMode").GetString());
        var source = Assert.Single(body.GetProperty("sources").EnumerateArray());
        Assert.Equal("lease.md", source.GetProperty("documentName").GetString());
        Assert.Contains("[1]", body.GetProperty("answer").GetString());
        // Phase 12 (ADR-0016): best similarity 0.9, cited Lease.
        Assert.Equal("high", body.GetProperty("confidence").GetString());
        Assert.Equal("This is a summary of your documents, not legal advice.", body.GetProperty("advice").GetString());
    }

    [Fact]
    public async Task Ask_with_weak_evidence_does_not_call_the_model_and_returns_no_confidence()
    {
        var search = new StubSearchService();
        var weak = Assert.Single(search.Results) with { VectorDistance = 0.6 }; // similarity 0.4 < 0.45
        search.Results = [weak];
        using var factory = Factory(chatEnabled: true, search);

        var response = await factory.CreateClient().PostAsJsonAsync("/api/ask", new { question = "What is the monthly rent?" }, Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("found").GetBoolean());
        Assert.Equal("none", body.GetProperty("confidence").GetString());
        Assert.Equal("The closest passages were too weak to answer from, so the model was not asked.", body.GetProperty("notice").GetString());
        Assert.Equal(0, body.GetProperty("sources").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("advice").ValueKind);
    }

    [Fact]
    public async Task Stream_sends_delta_events_then_done()
    {
        using var factory = Factory(chatEnabled: true, new StubSearchService());
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/ask/stream", new { question = "What is the monthly rent?" }, Json);
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        var events = text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(block => block.Split('\n')).ToList();
        Assert.All(events[..^1], block => Assert.Equal("event: delta", block[0]));
        var streamed = string.Concat(events[..^1].Select(block => JsonDocument.Parse(block[1]["data: ".Length..]).RootElement.GetProperty("text").GetString()));
        Assert.Equal("The rent is 2,400 per month, due on the first [1].", streamed);

        Assert.Equal("event: done", events[^1][0]);
        var done = JsonDocument.Parse(events[^1][1]["data: ".Length..]).RootElement;
        Assert.True(done.GetProperty("found").GetBoolean());
        Assert.Single(done.GetProperty("sources").EnumerateArray());
    }

    [Fact]
    public async Task Stream_keeps_503_status_when_model_is_down_before_the_first_byte()
    {
        var chat = new StubChatModel { FailWith = new ChatUnavailableException("Ollama is unreachable at http://localhost:11434.") { IsTransient = true } };
        using var factory = Factory(chatEnabled: true, new StubSearchService(), chat);

        var response = await factory.CreateClient().PostAsJsonAsync("/api/ask/stream", new { question = "rent?" }, Json);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("unreachable", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/api/ask")]
    [InlineData("/api/ask/stream")]
    public async Task Empty_question_is_rejected_with_400(string url)
    {
        using var factory = Factory(chatEnabled: true);

        var response = await factory.CreateClient().PostAsJsonAsync(url, new { question = " " }, Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("question is required", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Top_above_context_top_is_rejected_with_400()
    {
        using var factory = Factory(chatEnabled: true);

        var response = await factory.CreateClient().PostAsJsonAsync("/api/ask", new { question = "rent?", top = 9 }, Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Disabled_chat_answers_503_with_a_clear_message()
    {
        using var factory = Factory(chatEnabled: false);

        var response = await factory.CreateClient().PostAsJsonAsync("/api/ask", new { question = "rent?" }, Json);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("ollama pull qwen2.5:7b-instruct", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Llm_status_reports_configuration_and_reachability()
    {
        using var enabled = Factory(chatEnabled: true);
        using var disabled = Factory(chatEnabled: false);

        var up = await enabled.CreateClient().GetFromJsonAsync<JsonElement>("/api/system/llm-status");
        var off = await disabled.CreateClient().GetFromJsonAsync<JsonElement>("/api/system/llm-status");

        Assert.True(up.GetProperty("enabled").GetBoolean());
        Assert.True(up.GetProperty("reachable").GetBoolean());
        Assert.Equal("qwen2.5:7b-instruct", up.GetProperty("model").GetString());
        Assert.False(off.GetProperty("enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, off.GetProperty("reachable").ValueKind);
    }
}
