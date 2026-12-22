namespace PrivateRag.IntegrationTests;

using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using PrivateRag.Api;

/// <summary>
/// Hybrid search with a real Ollama bge-m3 model (work item 7.2). Opt-in:
/// set <c>PRIVATERAG_OLLAMA_TEST=1</c> and run Ollama with <c>bge-m3</c> pulled.
/// CI never sets it, so the test returns immediately there.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class LiveSearchTests
{
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromMinutes(5);

    private readonly ApiFixture _fixture;

    public LiveSearchTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    private const string LeaseText =
        "# Lease Agreement\n\n## Clause 1. Term\n\nThe lease begins on 1 March 2024 and ends on 28 February 2025. " +
        "The tenant shall pay rent on the first day of each month. The tenant shall pay rent on the first day of each month. " +
        "The tenant shall pay rent on the first day of each month. The tenant shall pay rent on the first day of each month.\n\n" +
        "## Clause 2. Rent\n\nMonthly rent is 1,450 euro excluding utilities. Late payment incurs a fee of five percent. " +
        "Rent increases each year according to the index. Rent increases each year according to the index. " +
        "Rent increases each year according to the index. Rent increases each year according to the index.\n\n" +
        "## Clause 3. Subletting\n\nThe tenant may not sublet the premises without written consent of the landlord. " +
        "The tenant may not sublet the premises without written consent of the landlord. " +
        "The tenant may not sublet the premises without written consent of the landlord.\n\n" +
        "## Clause 4. Pets\n\nNo pets are allowed in the apartment. No pets are allowed in the apartment. " +
        "No pets are allowed in the apartment. No pets are allowed in the apartment.";

    [Fact]
    public async Task Live_Lease_questions_retrieve_the_right_clause_hybrid_and_keyword_only()
    {
        if (Environment.GetEnvironmentVariable("PRIVATERAG_OLLAMA_TEST") != "1" || !_fixture.Available)
        {
            // Opt-in only: needs a running Ollama with bge-m3 (work item 7.2; CI skips it).
            return;
        }

        var endpoint = Environment.GetEnvironmentVariable("PRIVATERAG_OLLAMA_ENDPOINT") ?? "http://localhost:11434";
        var storage = Path.Combine(Path.GetTempPath(), "privaterag-live-" + Guid.NewGuid().ToString("N"));
        using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", _fixture.ConnectionString);
            builder.UseSetting("DocumentStorage:BasePath", storage);
            builder.UseSetting("Urls", "http://localhost:0");
            builder.UseSetting("Embedding:Enabled", "true");
            builder.UseSetting("Embedding:Provider", "ollama");
            builder.UseSetting("Embedding:Model", "bge-m3");
            builder.UseSetting("Embedding:Endpoint", endpoint);
            builder.UseSetting("Embedding:TimeoutSeconds", "300");
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, LoopbackRemoteIpFilter>());
        });

        try
        {
            using var client = host.CreateClient();
            var upload = await TestApi.UploadAsync(client, "live-lease.txt", LeaseText,
                ("docType", "Lease"), ("tags", "livelease"), ("documentDate", "2024-03-01"));
            upload.EnsureSuccessStatusCode();
            var id = (await upload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            await WaitReadyAsync(client, id);
            var document = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}");
            Assert.Equal("bge-m3", document.GetProperty("embeddingModel").GetString());

            // A paraphrase with no shared words with Clause 3 ("sublet", "consent", "landlord").
            var paraphrase = await SearchAsync(client, new { query = "can the tenant rent out the flat to someone else?", top = 3 });
            Assert.Equal("hybrid", paraphrase.GetProperty("mode").GetString());
            // The lease is short enough to be one chunk, so the clause is found in the chunk text.
            var first = paraphrase.GetProperty("results")[0];
            Assert.Equal("live-lease.txt", first.GetProperty("documentName").GetString());
            Assert.Contains("sublet", first.GetProperty("text").GetString());

            // An exact number is found by the keyword side as well.
            var amount = await SearchAsync(client, new { query = "1,450 euro", top = 3 });
            Assert.Contains(amount.GetProperty("results").EnumerateArray(),
                result => result.GetProperty("keywordRank").ValueKind != JsonValueKind.Null
                    && result.GetProperty("text").GetString()!.Contains("1,450 euro"));

            // Keyword-only mode on the same data, with embedding disabled.
            using var noEmbed = _fixture.CreateApiWithoutEmbedding();
            using var keywordClient = noEmbed.CreateClient();
            var keyword = await SearchAsync(keywordClient, new { query = "subletting", tags = new[] { "livelease" }, top = 3 });
            Assert.Equal("keyword", keyword.GetProperty("mode").GetString());
            Assert.Contains(keyword.GetProperty("results").EnumerateArray(),
                result => result.GetProperty("documentName").GetString() == "live-lease.txt"
                    && result.GetProperty("text").GetString()!.Contains("sublet"));
        }
        finally
        {
            if (Directory.Exists(storage))
            {
                Directory.Delete(storage, recursive: true);
            }
        }
    }

    private static async Task<JsonElement> SearchAsync(HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync("/api/search", body);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task WaitReadyAsync(HttpClient client, Guid id)
    {
        var deadline = DateTime.UtcNow + ReadyTimeout;
        while (DateTime.UtcNow < deadline)
        {
            var status = (await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}")).GetProperty("status").GetString();
            if (status == "Ready")
            {
                return;
            }

            Assert.False(status is "Failed" or "Quarantined", $"Live document {id} ended as {status}.");
            await Task.Delay(500);
        }

        Assert.Fail($"Live document {id} did not reach Ready within {ReadyTimeout}.");
    }
}
