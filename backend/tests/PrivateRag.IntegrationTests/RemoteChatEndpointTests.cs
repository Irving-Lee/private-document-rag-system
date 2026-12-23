namespace PrivateRag.IntegrationTests;

using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PrivateRag.Api;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Embeddings;
using PrivateRag.TestSupport;

/// <summary>
/// ADR-0015, PR #21: through HTTP on a host configured like a cloud setup (AllowCloud, chat endpoint
/// outside the machine), answers never use Restricted documents. Real search and the real answer
/// services; the cloud chat model and the cloud embedding model are the fixture's fakes.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class RemoteChatEndpointTests
{
    private const string RemoteChat = "https://llm.example.com";

    private const string LeaseText =
        "# Lease Agreement\n\n## Clause 4 Rent\n\nThe monthly rent is 2,400 dollars (Singapore dollars), payable on the first day of each month.\n\n";

    private const string TaxText =
        "# Tax assessment 2024\n\n## Rental income\nThe tax office allows a rent deduction of 1,200 dollars per month for the rented apartment.\n\n";

    private readonly ApiFixture _fixture;

    public RemoteChatEndpointTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    private static string UniqueTag() => "t" + Guid.NewGuid().ToString("N")[..12];

    private static WebApplicationFactory<Program> CreateRemoteChatHost(ApiFixture fixture, FakeChatModel chat) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", fixture.ConnectionString);
            builder.UseSetting("DocumentStorage:BasePath", Path.Combine(Path.GetTempPath(), "privaterag-it-remote-chat-" + Guid.NewGuid().ToString("N")));
            builder.UseSetting("Urls", "http://localhost:0");
            builder.UseSetting("Encryption:MasterKey", ApiFixture.TestKey);
            builder.UseSetting("Privacy:Mode", "AllowCloud");
            builder.UseSetting("Chat:Enabled", "true");
            builder.UseSetting("Chat:Endpoint", RemoteChat);
            builder.UseSetting("Embedding:Enabled", "true");
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, LoopbackRemoteIpFilter>());
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IChatModel>();
                services.AddSingleton<IChatModel>(chat);
                services.RemoveAll<IEmbeddingModel>();
                services.AddSingleton<IEmbeddingModel>(fixture.Embedding);
            });
        });

    private static WebApplicationFactory<Program> CreateLocalChatHost(ApiFixture fixture, FakeChatModel chat) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", fixture.ConnectionString);
            builder.UseSetting("DocumentStorage:BasePath", Path.Combine(Path.GetTempPath(), "privaterag-it-local-chat-" + Guid.NewGuid().ToString("N")));
            builder.UseSetting("Urls", "http://localhost:0");
            builder.UseSetting("Encryption:MasterKey", ApiFixture.TestKey);
            builder.UseSetting("Chat:Enabled", "true");
            builder.UseSetting("Embedding:Enabled", "false");
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, LoopbackRemoteIpFilter>());
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IChatModel>();
                services.AddSingleton<IChatModel>(chat);
            });
        });

    private static async Task UploadReadyAsync(HttpClient client, string fileName, string text, string docType, string tag, List<Guid> created)
    {
        var response = await TestApi.UploadAsync(client, fileName, text + $"\nReference: {tag}.\n", [("tags", tag), ("docType", docType)]);
        response.EnsureSuccessStatusCode();
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        created.Add(id);
        await TestApi.WaitForStatusAsync(client, id, "Ready");
    }

    /// <summary>
    /// These tests send text to a "remote" model, so their audit records have <c>wasCloudCall=true</c>.
    /// Deleting the documents scrubs those records (FR-7) and keeps the shared database clean for the
    /// other tests (for example the cloud-only audit query).
    /// </summary>
    private static async Task DeleteAsync(HttpClient client, IEnumerable<Guid> documentIds)
    {
        foreach (var id in documentIds)
        {
            (await client.DeleteAsync($"/api/documents/{id}")).EnsureSuccessStatusCode();
        }
    }

    private static void AssertNoRestrictedText(IEnumerable<IReadOnlyList<ChatMessage>> calls) =>
        Assert.All(calls, call =>
        {
            var prompt = string.Concat(call.Select(m => m.Content));
            Assert.DoesNotContain("tax office", prompt);
            Assert.DoesNotContain("1,200", prompt);
        });

    [Fact]
    public async Task Ask_WithRemoteChatEndpoint_DropsRestrictedSourcesAndSaysSo()
    {
        if (!_fixture.Available)
        {
            return;
        }

        var chat = new FakeChatModel { Answer = _ => "The monthly rent is 2,400 dollars [1]." };
        using var host = CreateRemoteChatHost(_fixture, chat);
        using var client = host.CreateClient();
        var created = new List<Guid>();
        try
        {
            var tag = UniqueTag();
            await UploadReadyAsync(client, "lease.md", LeaseText, "Lease", tag, created);
            await UploadReadyAsync(client, "tax-letter.md", TaxText, "Tax", tag, created);

            // Both documents match the question; only the lease may reach the remote model.
            var response = await client.PostAsJsonAsync("/api/ask", new { question = "What is the monthly rent?", tags = new[] { tag } });
            response.EnsureSuccessStatusCode();
            var answer = await response.Content.ReadFromJsonAsync<JsonElement>();

            Assert.True(answer.GetProperty("found").GetBoolean());
            Assert.False(answer.GetProperty("processedLocally").GetBoolean());
            Assert.Contains("restricted documents (Medical, Tax) matched", answer.GetProperty("notice").GetString());
            Assert.Equal("lease.md", answer.GetProperty("sources").EnumerateArray().Single().GetProperty("documentName").GetString());
            Assert.Equal(1, chat.Calls.Single()[1].Content.Split("<<<SOURCE").Length - 1);
            AssertNoRestrictedText(chat.Calls);
        }
        finally
        {
            await DeleteAsync(client, created);
        }
    }

    [Fact]
    public async Task Ask_WithRemoteChatEndpoint_DoesNotCallTheModelForRestrictedOnlyResults()
    {
        if (!_fixture.Available)
        {
            return;
        }

        var chat = new FakeChatModel();
        using var host = CreateRemoteChatHost(_fixture, chat);
        using var client = host.CreateClient();
        var created = new List<Guid>();
        try
        {
            var tag = UniqueTag();
            await UploadReadyAsync(client, "tax-letter.md", TaxText, "Tax", tag, created);

            var response = await client.PostAsJsonAsync("/api/ask", new { question = "What rent deduction does the tax office allow?", tags = new[] { tag } });
            response.EnsureSuccessStatusCode();
            var answer = await response.Content.ReadFromJsonAsync<JsonElement>();

            Assert.False(answer.GetProperty("found").GetBoolean());
            Assert.Empty(answer.GetProperty("sources").EnumerateArray());
            Assert.Equal(PromptBuilder.NotFoundAnswer, answer.GetProperty("answer").GetString());
            Assert.Contains("restricted documents (Medical, Tax) matched", answer.GetProperty("notice").GetString());
            Assert.Equal(0, chat.CallCount);
        }
        finally
        {
            await DeleteAsync(client, created);
        }
    }

    [Fact]
    public async Task Ask_WithLocalChatEndpoint_StillUsesRestrictedSources()
    {
        if (!_fixture.Available)
        {
            return;
        }

        var chat = new FakeChatModel { Answer = _ => "The tax office allows a 1,200 dollar rent deduction per month [1]." };
        using var host = CreateLocalChatHost(_fixture, chat);
        using var client = host.CreateClient();
        var created = new List<Guid>();
        try
        {
            var tag = UniqueTag();
            await UploadReadyAsync(client, "tax-letter.md", TaxText, "Tax", tag, created);

            var response = await client.PostAsJsonAsync("/api/ask", new { question = "What rent deduction does the tax office allow?", tags = new[] { tag } });
            response.EnsureSuccessStatusCode();
            var answer = await response.Content.ReadFromJsonAsync<JsonElement>();

            Assert.True(answer.GetProperty("found").GetBoolean());
            Assert.True(answer.GetProperty("processedLocally").GetBoolean());
            Assert.DoesNotContain("restricted", answer.GetProperty("notice").GetString() ?? string.Empty);
            Assert.Equal("tax-letter.md", answer.GetProperty("sources").EnumerateArray().Single().GetProperty("documentName").GetString());
            Assert.Contains("tax office", chat.Calls.Single()[1].Content);
        }
        finally
        {
            await DeleteAsync(client, created);
        }
    }

    [Fact]
    public async Task Conversation_WithRemoteChatEndpoint_SendsNoHistoryAndNoRestrictedText()
    {
        if (!_fixture.Available)
        {
            return;
        }

        var chat = new FakeChatModel
        {
            Answer = prompt => prompt[1].Content.Contains("Sources: none", StringComparison.Ordinal)
                ? PromptBuilder.NotFoundAnswer
                : "The monthly rent is 2,400 dollars, payable on the first [1].",
        };
        using var host = CreateRemoteChatHost(_fixture, chat);
        using var client = host.CreateClient();
        var created = new List<Guid>();
        try
        {
            var tag = UniqueTag();
            await UploadReadyAsync(client, "lease.md", LeaseText, "Lease", tag, created);
            await UploadReadyAsync(client, "tax-letter.md", TaxText, "Tax", tag, created);

            var conversation = await client.PostAsync("/api/conversations", null);
            conversation.EnsureSuccessStatusCode();
            var conversationId = (await conversation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            try
            {
                var first = await client.PostAsJsonAsync($"/api/conversations/{conversationId}/ask", new { question = "What is the monthly rent?", tags = new[] { tag } });
                first.EnsureSuccessStatusCode();
                var firstAnswer = await first.Content.ReadFromJsonAsync<JsonElement>();
                Assert.True(firstAnswer.GetProperty("answer").GetProperty("found").GetBoolean());
                Assert.False(firstAnswer.GetProperty("processedLocally").GetBoolean());
                Assert.Equal("lease.md", firstAnswer.GetProperty("answer").GetProperty("sources").EnumerateArray().Single().GetProperty("documentName").GetString());

                var second = await client.PostAsJsonAsync($"/api/conversations/{conversationId}/ask", new { question = "And what rent deduction does the tax office allow?", tags = new[] { tag } });
                second.EnsureSuccessStatusCode();
                var secondAnswer = await second.Content.ReadFromJsonAsync<JsonElement>();

                // Without earlier turns the rewriter is not called: the question is searched as typed.
                Assert.Equal("And what rent deduction does the tax office allow?", secondAnswer.GetProperty("question").GetProperty("searchQuery").GetString());

                // Only the tax letter matches the follow-up: it is withheld, the model is not called again,
                // and the user is told why instead of "no matching documents".
                Assert.False(secondAnswer.GetProperty("answer").GetProperty("found").GetBoolean());
                Assert.Contains("restricted documents (Medical, Tax) matched", secondAnswer.GetProperty("notice").GetString());
                Assert.Equal(1, chat.CallCount);
                AssertNoRestrictedText(chat.Calls);
            }
            finally
            {
                await client.DeleteAsync($"/api/conversations/{conversationId}");
            }
        }
        finally
        {
            await DeleteAsync(client, created);
        }
    }
}
