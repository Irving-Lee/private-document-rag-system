namespace PrivateRag.IntegrationTests;

using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PrivateRag.Api;

/// <summary>
/// Answers with a real Ollama chat model. Opt-in: set <c>PRIVATERAG_OLLAMA_TEST=1</c> and run
/// Ollama with the chat model pulled (default <c>qwen2.5:7b-instruct</c>). CI never sets it.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class LiveAnswerTests
{
    private const string LeaseText =
        "# Lease Agreement\n\n## Clause 4 Rent\n\nThe monthly rent is 2,400 dollars, payable on the first day of each month.\n\n" +
        "## Clause 9 Pets\n\nNo pets are allowed in the premises without the written consent of the landlord.\n\n" +
        "## Clause 12 Security deposit\n\nThe security deposit is equal to two months' rent and is refundable within 30 days after the lease ends.\n\n";

    private readonly ApiFixture _fixture;

    public LiveAnswerTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Live_ollama_answers_rent_question_with_a_citation()
    {
        if (Environment.GetEnvironmentVariable("PRIVATERAG_OLLAMA_TEST") != "1" || !_fixture.Available)
        {
            // Opt-in only (Phase 6 live check; CI skips it).
            return;
        }

        var tag = "live" + Guid.NewGuid().ToString("N")[..10];
        var storage = Path.Combine(Path.GetTempPath(), "privaterag-live-answer-" + Guid.NewGuid().ToString("N"));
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

            var response = await client.PostAsJsonAsync("/api/ask", new { question = "What is the monthly rent and when is it due?", tags = new[] { tag } });
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();

            var answer = body.GetProperty("answer").GetString()!;
            Assert.True(body.GetProperty("found").GetBoolean(), answer);
            Assert.Contains("2,400", answer);
            var source = Assert.Single(body.GetProperty("sources").EnumerateArray());
            Assert.Contains("2,400", source.GetProperty("text").GetString());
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
