namespace PrivateRag.IntegrationTests;

using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PrivateRag.Api;

/// <summary>
/// Follow-up conversation with a real Ollama chat model. Opt-in: <c>PRIVATERAG_OLLAMA_TEST=1</c>
/// and the chat model pulled (default qwen2.5:7b-instruct). CI never sets it.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class LiveConversationTests
{
    private const string LeaseText =
        "# Lease Agreement\n\n## Clause 2. Rent\n\nThe monthly rent is 1,450 euro excluding utilities, due on the first day of each month.\n\n" +
        "## Clause 4. Pets\n\nNo pets are allowed in the apartment.\n\n" +
        "## Clause 5. Notice\n\nThe tenant must give 60 days written notice before leaving.\n\n";

    private readonly ApiFixture _fixture;

    public LiveConversationTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Live_follow_up_question_uses_the_previous_turn()
    {
        if (Environment.GetEnvironmentVariable("PRIVATERAG_OLLAMA_TEST") != "1" || !_fixture.Available)
        {
            return;
        }

        var tag = "lc" + Guid.NewGuid().ToString("N")[..10];
        var storage = Path.Combine(Path.GetTempPath(), "privaterag-live-conv-" + Guid.NewGuid().ToString("N"));
        using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", _fixture.ConnectionString);
            builder.UseSetting("DocumentStorage:BasePath", storage);
            builder.UseSetting("Urls", "http://localhost:0");
            builder.UseSetting("Embedding:Enabled", "true");
            builder.UseSetting("Embedding:Provider", "ollama");
            builder.UseSetting("Embedding:Model", "bge-m3");
            builder.UseSetting("Embedding:Endpoint", Environment.GetEnvironmentVariable("PRIVATERAG_OLLAMA_ENDPOINT") ?? "http://localhost:11434");
            builder.UseSetting("Chat:Enabled", "true");
            builder.UseSetting("Chat:Model", Environment.GetEnvironmentVariable("PRIVATERAG_CHAT_MODEL") ?? "qwen2.5:7b-instruct");
            builder.UseSetting("Chat:Endpoint", Environment.GetEnvironmentVariable("PRIVATERAG_OLLAMA_ENDPOINT") ?? "http://localhost:11434");
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, LoopbackRemoteIpFilter>());
        });

        try
        {
            using var client = host.CreateClient();
            var upload = await TestApi.UploadAsync(client, "lease.md", LeaseText + $"\nReference: {tag}.\n", [("tags", tag), ("docType", "Lease")]);
            upload.EnsureSuccessStatusCode();
            var id = (await upload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            await TestApi.WaitForStatusAsync(client, id, "Ready");

            var conversation = await client.PostAsync("/api/conversations", null);
            conversation.EnsureSuccessStatusCode();
            var conversationId = (await conversation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

            var first = await client.PostAsJsonAsync($"/api/conversations/{conversationId}/ask", new { question = "What is the monthly rent?", tags = new[] { tag } });
            first.EnsureSuccessStatusCode();
            var second = await client.PostAsJsonAsync($"/api/conversations/{conversationId}/ask", new { question = "And when is it due?", tags = new[] { tag } });
            second.EnsureSuccessStatusCode();
            var body = await second.Content.ReadFromJsonAsync<JsonElement>();

            Assert.Equal("When is the monthly rent due?", body.GetProperty("question").GetProperty("searchQuery").GetString());
            Assert.True(body.GetProperty("answer").GetProperty("found").GetBoolean(), body.GetProperty("answer").GetProperty("content").GetString());
            Assert.Contains("first", body.GetProperty("answer").GetProperty("content").GetString(), StringComparison.OrdinalIgnoreCase);
            Assert.Contains(body.GetProperty("answer").GetProperty("sources").EnumerateArray(), s => s.GetProperty("text").GetString()!.Contains("1,450"));
        }
        finally
        {
            if (Directory.Exists(storage))
            {
                Directory.Delete(storage, recursive: true);
            }
        }
    }
}
