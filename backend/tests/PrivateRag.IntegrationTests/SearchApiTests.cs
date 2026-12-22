namespace PrivateRag.IntegrationTests;

using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using PrivateRag.Application.Embeddings;
using PrivateRag.Domain.Entities;
using PrivateRag.Domain.Enums;
using PrivateRag.Infrastructure.Persistence;

/// <summary>
/// Hybrid search end to end (work item 7.1): real PostgreSQL with the GIN full-text index and
/// pgvector, the API in-process, and the fixture's <see cref="PrivateRag.TestSupport.FakeEmbeddingModel"/>
/// as the embedding provider.
/// </summary>
/// <remarks>
/// The fixture's database is shared by the whole serialized collection, so every test tags its
/// documents with a unique tag and filters on it. The vector side always returns its nearest
/// neighbours, so without a filter any Ready document could show up.
/// </remarks>
[Collection(ApiCollection.Name)]
public sealed class SearchApiTests
{
    private readonly ApiFixture _fixture;

    public SearchApiTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    private static string UniqueWord() => "quasar" + Guid.NewGuid().ToString("N")[..10];

    private static string UniqueTag() => "t" + Guid.NewGuid().ToString("N")[..12];

    private static string Repeated(string text) => string.Join(" ", Enumerable.Repeat(text, 120));

    private static async Task<JsonElement> SearchAsync(HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync("/api/search", body);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static JsonElement[] Results(JsonElement response) =>
        response.GetProperty("results").EnumerateArray().ToArray();

    private static Guid DocumentId(JsonElement result) => result.GetProperty("documentId").GetGuid();

    /// <summary>Uploads a tagged text file and waits until it is Ready.</summary>
    private static async Task<Guid> UploadReadyAsync(
        HttpClient client, string fileName, string text, string tag, params (string Name, string Value)[] more)
    {
        var response = await TestApi.UploadAsync(client, fileName, text, [("tags", tag), .. more]);
        response.EnsureSuccessStatusCode();
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await TestApi.WaitForStatusAsync(client, id, "Ready");
        return id;
    }

    [Fact]
    public async Task Exact_term_is_found_by_the_keyword_side_with_location_data()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var word = UniqueWord();
        var tag = UniqueTag();
        var id = await UploadReadyAsync(client, $"{word}.txt",
            $"# Agreement\n\n## Clause 1. Special\n\n{Repeated($"The special term {word} applies.")}", tag);

        var response = await SearchAsync(client, new { query = word, top = 3, tags = new[] { tag } });

        Assert.Equal("hybrid", response.GetProperty("mode").GetString());
        var results = Results(response);
        Assert.NotEmpty(results);
        Assert.All(results, result => Assert.Equal(id, DocumentId(result))); // long text: several chunks, all match
        var result = results[0];
        Assert.True(result.GetProperty("keywordRank").GetInt32() >= 1);
        Assert.True(result.GetProperty("vectorRank").GetInt32() >= 1);
        Assert.Equal("both", result.GetProperty("matchMode").GetString());
        Assert.StartsWith("Agreement › Clause 1. Special", result.GetProperty("sectionPath").GetString());
        Assert.True(result.GetProperty("pageStart").GetInt32() >= 1);
        Assert.Contains(word, result.GetProperty("snippet").GetString());
        Assert.Contains(word, result.GetProperty("text").GetString());
        Assert.False(result.TryGetProperty("contextHeader", out _));
        Assert.True(result.GetProperty("score").GetDouble() > 0);
    }

    [Fact]
    public async Task A_paraphrase_is_found_by_the_vector_side_only()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var tag = UniqueTag();
        const string text = "The employer pays for home relocation up to two thousand euros.";
        // The query shares no words (after stemming) with the text, so only the vector side can find it.
        const string query = "moving costs reimbursement";
        var documentId = await SeedEmbeddedDocumentAsync(text, tag, query);

        var response = await SearchAsync(client, new { query, top = 5, tags = new[] { tag } });

        var result = Results(response).First();
        Assert.Equal(documentId, DocumentId(result));
        Assert.Equal("vector", result.GetProperty("matchMode").GetString());
        Assert.Equal(1, result.GetProperty("vectorRank").GetInt32());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("keywordRank").ValueKind);
        Assert.True(result.GetProperty("vectorDistance").GetDouble() < 0.01);
        Assert.Contains("relocation", result.GetProperty("text").GetString());
    }

    [Fact]
    public async Task Filters_on_type_tags_and_date_apply_to_both_sides()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var word = UniqueWord();
        var tag = UniqueTag();
        // Uploads with identical content are deduplicated, so each file gets its own text.
        var body = Repeated($"Coverage word {word}.");
        var insurance = await UploadReadyAsync(client, $"{word}-policy.txt", $"# Policy\n\n## Coverage\n\n{body} Home cover.", tag + "-home",
            ("docType", "Insurance"), ("documentDate", "2023-06-15"));
        var housingLease = await UploadReadyAsync(client, $"{word}-housing.txt", $"# Policy\n\n## Coverage\n\n{body} Housing cover.", tag + "-housing",
            ("docType", "Lease"), ("documentDate", "2024-03-01"));

        async Task<Guid[]> SearchIdsAsync(string[]? docTypes = null, string[]? tags = null, string? dateTo = null) =>
            Results(await SearchAsync(client, new { query = word, top = 10, docTypes, tags, documentDateTo = dateTo }))
                .Select(DocumentId)
                .Distinct()
                .ToArray();

        Assert.Equal([housingLease], await SearchIdsAsync(docTypes: new[] { "lease" }));
        Assert.Equal([housingLease], await SearchIdsAsync(tags: [tag + "-housing"]));
        Assert.Equal([insurance], await SearchIdsAsync(dateTo: "2023-12-31"));
        Assert.Empty(await SearchIdsAsync(docTypes: new[] { "lease" }, dateTo: "2023-12-31"));
    }

    [Fact]
    public async Task Embedding_disabled_gives_keyword_only_results_with_a_notice()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var word = UniqueWord();
        var tag = UniqueTag();
        var id = await UploadReadyAsync(client, $"{word}.txt", $"# Note\n\n## Details\n\n{Repeated($"The term {word} appears here.")}", tag);

        using var factory = _fixture.CreateApiWithoutEmbedding();
        using var noEmbedClient = factory.CreateClient();

        var response = await SearchAsync(noEmbedClient, new { query = word, top = 3, tags = new[] { tag } });

        Assert.Equal("keyword", response.GetProperty("mode").GetString());
        Assert.Contains("disabled", response.GetProperty("notice").GetString());
        var result = Results(response).First();
        Assert.Equal(id, DocumentId(result));
        Assert.Equal("keyword", result.GetProperty("matchMode").GetString());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("vectorDistance").ValueKind);
        Assert.True(result.GetProperty("keywordScore").GetDouble() > 0);
    }

    [Fact]
    public async Task Provider_failure_degrades_to_keyword_results_instead_of_failing()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var word = UniqueWord();
        var tag = UniqueTag();
        var id = await UploadReadyAsync(client, "provider.txt", $"# Note\n\n## Details\n\n{Repeated($"The term {word} appears here.")}", tag);

        _fixture.Embedding.FailOnCall = _ => new EmbeddingProviderException("Embedding provider ollama is unreachable.", isTransient: true);
        try
        {
            var response = await SearchAsync(client, new { query = word, top = 3, tags = new[] { tag } });

            Assert.Equal("keyword", response.GetProperty("mode").GetString());
            Assert.Contains("did not respond", response.GetProperty("notice").GetString());
            var result = Results(response).First();
            Assert.Equal(id, DocumentId(result));
            Assert.Equal("keyword", result.GetProperty("matchMode").GetString());
        }
        finally
        {
            _fixture.Embedding.FailOnCall = null;
        }
    }

    [Fact]
    public async Task Documents_that_are_not_ready_are_not_searchable()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var word = UniqueWord();
        var tag = UniqueTag();
        var failUntil = _fixture.Embedding.CallCount + 1;
        _fixture.Embedding.FailOnCall = call =>
            call <= failUntil ? new EmbeddingProviderException("Embedding provider ollama is unreachable.", isTransient: true) : null;

        Guid failedId;
        try
        {
            var response = await TestApi.UploadAsync(client, $"{word}.txt", $"# Note\n\n## Details\n\n{Repeated($"The term {word} appears here.")}", ("tags", tag));
            response.EnsureSuccessStatusCode();
            failedId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            var failed = await TestApi.WaitForStatusAsync(client, failedId, "Failed");
            Assert.True(failed.GetProperty("chunkCount").GetInt32() >= 1); // chunks exist, but no vectors
        }
        finally
        {
            _fixture.Embedding.FailOnCall = null;
        }

        // The chunk text contains the word, so only the Ready filter can keep it out.
        foreach (var top in new[] { 10, 50 })
        {
            Assert.DoesNotContain(Results(await SearchAsync(client, new { query = word, top, tags = new[] { tag } })),
                result => DocumentId(result) == failedId);
        }
    }

    [Fact]
    public async Task Invalid_input_returns_400_problem_details()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();

        var response = await client.PostAsJsonAsync("/api/search", new { query = "rent", top = 51 });

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("top must be between 1 and 50", problem.GetProperty("detail").GetString());
    }

    /// <summary>
    /// A Ready document whose vector equals the query embedding of <paramref name="embeddedAs"/>, which shares
    /// no words with the text: the keyword side cannot find it, the vector side must.
    /// </summary>
    private async Task<Guid> SeedEmbeddedDocumentAsync(string text, string tag, string embeddedAs)
    {
        var documentId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var document = Document.Create(
            documentId, "moving.txt", "moving.txt", Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            "text/plain", ".txt", text.Length, DocumentType.Contract, [tag], new DateOnly(2024, 2, 2), now);
        document.StartExtraction(now);
        document.StartChunking(now);
        document.StartEmbedding(now);
        document.ReportEmbeddingProgress(1, 1, now);
        document.MarkReady(1, 1, _fixture.Embedding.ModelId, now);

        var chunk = new DocumentChunk(documentId, 0, text, 0, text.Length, 1, 1, now, "Policy › Relocation");
        chunk.RecordEmbeddedTextHash(EmbeddedTextHash(chunk.ContextHeader + "\n\n" + text));
        document.Chunks.Add(chunk);

        using var scope = _fixture.CreateScope();
        // chunk_embeddings references embedding_models, so the fake model needs its row first.
        await scope.ServiceProvider.GetRequiredService<IEmbeddingModelRegistry>()
            .EnsureRegisteredAsync(_fixture.Embedding);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Documents.Add(document);
        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<IChunkEmbeddingStore>().AddRangeAsync(
        [
            ChunkEmbedding.Restore(Guid.NewGuid(), chunk.Id, _fixture.Embedding.ModelId, 1024, _fixture.Embedding.Embed(embeddedAs), now)
        ]);

        return documentId;
    }

    private static string EmbeddedTextHash(string text) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));
}
