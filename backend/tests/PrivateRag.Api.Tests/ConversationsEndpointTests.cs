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
using PrivateRag.TestSupport;

/// <summary>
/// Phase 7 (ADR-0011): <c>/api/conversations</c> with an in-memory store, stub search and the
/// fake model; no database is needed.
/// </summary>
public sealed class ConversationsEndpointTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static WebApplicationFactory<Program> Factory(FakeConversationStore store, FakeChatModel? chat = null, Action<FakeSearchService>? search = null)
    {
        var searchService = new FakeSearchService
        {
            Response = new SearchResponseDto("hybrid", null, 1,
            [
                new(Guid.NewGuid(), Guid.NewGuid(), "lease.md", "Lease", ["rent"], null, 0, 2, 2, "Clause 2. Rent",
                    "Clause 2. Rent\nMonthly rent is 1,450 euro.", "Monthly rent is 1,450 euro", "hybrid", 0.9, 1, 1, 0.1, 0.8),
            ]),
        };
        search?.Invoke(searchService);
        chat ??= new FakeChatModel { Answer = _ => "The rent is 1,450 euro [1]." };

        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", "Host=localhost;Port=5432;Database=unused;Username=unused;Password=unused");
            builder.UseSetting("Chat:Enabled", "true");
            builder.UseSetting("Chat:MaxMessagesPerConversation", "10");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IChatModel>();
                services.AddSingleton<IChatModel>(chat);
                services.RemoveAll<ISearchService>();
                services.AddSingleton<ISearchService>(searchService);
                services.RemoveAll<IConversationStore>();
                services.AddSingleton<IConversationStore>(store);
            });
        });
    }

    private static async Task<Guid> CreateAsync(HttpClient client)
    {
        var response = await client.PostAsync("/api/conversations", null);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Conversation_lifecycle_create_list_get_delete()
    {
        var store = new FakeConversationStore();
        using var factory = Factory(store);
        var client = factory.CreateClient();

        var id = await CreateAsync(client);
        var list = await client.GetFromJsonAsync<JsonElement>("/api/conversations");
        Assert.Equal(id, list.EnumerateArray().Single().GetProperty("id").GetGuid());
        Assert.Equal("New conversation", list.EnumerateArray().Single().GetProperty("title").GetString());

        var get = await client.GetFromJsonAsync<JsonElement>($"/api/conversations/{id}");
        Assert.Empty(get.GetProperty("messages").EnumerateArray());

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/conversations/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/conversations/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/conversations/{id}")).StatusCode);
    }

    [Fact]
    public async Task Two_turns_are_stored_with_sources_and_the_rewritten_query()
    {
        var store = new FakeConversationStore();
        using var factory = Factory(store);
        var client = factory.CreateClient();
        var id = await CreateAsync(client);

        await client.PostAsJsonAsync($"/api/conversations/{id}/ask", new { question = "What is the monthly rent?" }, Json);
        var second = await client.PostAsJsonAsync($"/api/conversations/{id}/ask", new { question = "What is the rent?" }, Json);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var body = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("What is the monthly rent?", body.GetProperty("title").GetString()); // title = first question

        var conversation = await client.GetFromJsonAsync<JsonElement>($"/api/conversations/{id}");
        var messages = conversation.GetProperty("messages").EnumerateArray().ToArray();
        Assert.Equal(4, messages.Length);
        Assert.Equal("user", messages[0].GetProperty("role").GetString());
        Assert.Single(messages[1].GetProperty("sources").EnumerateArray());
        Assert.Equal("lease.md", messages[1].GetProperty("sources")[0].GetProperty("documentName").GetString());
        Assert.NotEqual(Guid.Empty, messages[1].GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Stream_sends_meta_delta_and_done()
    {
        var store = new FakeConversationStore();
        using var factory = Factory(store);
        var client = factory.CreateClient();
        var id = await CreateAsync(client);

        var response = await client.PostAsJsonAsync($"/api/conversations/{id}/stream", new { question = "rent?" }, Json);
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("event: meta", text);
        Assert.Contains("\"searchQuery\":\"rent?\"", text);
        Assert.Contains("event: delta", text);
        Assert.Contains("event: done", text);
        Assert.Equal(2, (await store.ListAsync(10)).Single().MessageCount);
    }

    [Theory]
    [InlineData("/api/conversations/{0}/ask")]
    [InlineData("/api/conversations/{0}/stream")]
    public async Task Unknown_conversation_is_404_even_for_the_stream(string path)
    {
        using var factory = Factory(new FakeConversationStore());
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(string.Format(path, Guid.NewGuid()), new { question = "rent?" }, Json);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Full_conversation_is_409_on_ask_and_before_the_stream_starts()
    {
        var store = new FakeConversationStore();
        var conversation = store.Seed(10);
        using var factory = Factory(store);
        var client = factory.CreateClient();

        var ask = await client.PostAsJsonAsync($"/api/conversations/{conversation.Id}/ask", new { question = "rent?" }, Json);
        var stream = await client.PostAsJsonAsync($"/api/conversations/{conversation.Id}/stream", new { question = "rent?" }, Json);

        Assert.Equal(HttpStatusCode.Conflict, ask.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stream.StatusCode);
    }

    [Fact]
    public async Task Empty_question_is_400()
    {
        var store = new FakeConversationStore();
        using var factory = Factory(store);
        var client = factory.CreateClient();
        var id = await CreateAsync(client);

        var response = await client.PostAsJsonAsync($"/api/conversations/{id}/stream", new { question = "" }, Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("question is required", await response.Content.ReadAsStringAsync());
    }
}
