namespace PrivateRag.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PrivateRag.Application.Embeddings;
using PrivateRag.Domain.Entities;
using PrivateRag.Infrastructure.Persistence;

/// <summary>
/// Embedding stage end to end (work items 5.1–5.5, 6.1–6.3) with the fixture's
/// <see cref="PrivateRag.TestSupport.FakeEmbeddingModel"/> standing in for Ollama.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class EmbeddingPipelineTests
{
    private readonly ApiFixture _fixture;

    public EmbeddingPipelineTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    private static string UniqueText(string topic) =>
        $"# Lease Agreement\n\n## Clause {Guid.NewGuid().ToString("N")[..8]}\n\n" + string.Join(" ", Enumerable.Repeat(topic, 300));

    [Fact]
    public async Task Upload_StoresOneVectorPerChunkAndMarksReadyWithModel()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var id = await TestApi.UploadAndWaitReadyAsync(client, "lease.txt", UniqueText("tenant"));

        var document = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}");
        var chunkCount = document.GetProperty("chunkCount").GetInt32();
        Assert.True(chunkCount >= 1);
        Assert.Equal(chunkCount, document.GetProperty("embeddedChunkCount").GetInt32());
        Assert.Equal("fake-embed", document.GetProperty("embeddingModel").GetString());

        using var scope = _fixture.CreateScope();
        var rows = await GetEmbeddingRowsAsync(scope, id);
        Assert.Equal(chunkCount, rows.Count);
        Assert.All(rows, row => Assert.Equal((1024, "fake-embed"), (row.Dimensions, row.ModelId)));

        var modelRow = await scope.ServiceProvider.GetRequiredService<AppDbContext>().EmbeddingModels
            .SingleAsync(model => model.ModelId == "fake-embed");
        Assert.Equal(("fake", 1024, "l2"), (modelRow.Provider, modelRow.Dimensions, modelRow.Normalization));

        var chunks = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}/chunks");
        foreach (var chunk in chunks.GetProperty("items").EnumerateArray())
        {
            Assert.False(string.IsNullOrWhiteSpace(chunk.GetProperty("contextHeader").GetString()));
            Assert.Contains("fake-embed", chunk.GetProperty("embeddedModels").EnumerateArray().Select(m => m.GetString()));
        }
    }

    [Fact]
    public async Task Reindex_ReusesVectorsForUnchangedChunksWithoutCallingTheModel()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var id = await TestApi.UploadAndWaitReadyAsync(client, "reuse.txt", UniqueText("subletting"));
        var callsAfterUpload = _fixture.Embedding.CallCount;
        List<Guid> originalChunkIds;
        using (var scope = _fixture.CreateScope())
        {
            originalChunkIds = (await GetEmbeddingRowsAsync(scope, id)).Select(row => row.ChunkId).ToList();
        }

        var reindex = await client.PostAsync($"/api/documents/{id}/reindex", null);
        Assert.Equal(HttpStatusCode.Accepted, reindex.StatusCode);
        var document = await TestApi.WaitForStatusAsync(client, id, "Ready");

        Assert.Equal(callsAfterUpload, _fixture.Embedding.CallCount);
        Assert.Equal(document.GetProperty("chunkCount").GetInt32(), document.GetProperty("embeddedChunkCount").GetInt32());

        using var verifyScope = _fixture.CreateScope();
        var rows = await GetEmbeddingRowsAsync(verifyScope, id);
        Assert.Equal(originalChunkIds.Count, rows.Count);
        Assert.Empty(originalChunkIds.Intersect(rows.Select(row => row.ChunkId))); // fresh chunk ids, same count
    }

    [Fact]
    public async Task ProviderFailure_MarksFailedKeepsChunksAndReindexRecovers()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var failUntil = _fixture.Embedding.CallCount + 1;
        _fixture.Embedding.FailOnCall = call =>
            call <= failUntil ? new EmbeddingProviderException("Embedding provider ollama is unreachable at http://localhost:11434.", isTransient: true) : null;

        try
        {
            var response = await TestApi.UploadAsync(client, "down.txt", UniqueText("rent"));
            response.EnsureSuccessStatusCode();
            var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

            var failed = await TestApi.WaitForStatusAsync(client, id, "Failed");
            var message = failed.GetProperty("errorMessage").GetString();
            Assert.Contains("unreachable", message);
            Assert.Contains("reindex", message);
            Assert.True(failed.GetProperty("chunkCount").GetInt32() >= 1);
            Assert.Equal(0, failed.GetProperty("embeddedChunkCount").GetInt32());

            // Chunks were kept for inspection and reuse.
            var chunks = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}/chunks");
            Assert.Equal(failed.GetProperty("chunkCount").GetInt32(), chunks.GetProperty("total").GetInt32());
        }
        finally
        {
            _fixture.Embedding.FailOnCall = null;
        }

        var failedId = await LastDocumentIdAsync(client, "down.txt");
        var reindex = await client.PostAsync($"/api/documents/{failedId}/reindex", null);
        Assert.Equal(HttpStatusCode.Accepted, reindex.StatusCode);
        var recovered = await TestApi.WaitForStatusAsync(client, failedId, "Ready");
        Assert.Equal(recovered.GetProperty("chunkCount").GetInt32(), recovered.GetProperty("embeddedChunkCount").GetInt32());
    }

    [Fact]
    public async Task EmbeddingStatus_ReportsProviderAndReachabilityWithoutSecrets()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();

        var status = await client.GetFromJsonAsync<JsonElement>("/api/system/embedding-status");
        Assert.True(status.GetProperty("enabled").GetBoolean());
        Assert.Equal("ollama", status.GetProperty("provider").GetString());
        Assert.Equal("fake-embed", status.GetProperty("model").GetString());
        Assert.Equal(1024, status.GetProperty("dimensions").GetInt32());
        Assert.True(status.GetProperty("reachable").GetBoolean());
        Assert.False(status.TryGetProperty("apiKey", out _));

        _fixture.Embedding.Reachable = false;
        try
        {
            var down = await client.GetFromJsonAsync<JsonElement>("/api/system/embedding-status");
            Assert.False(down.GetProperty("reachable").GetBoolean());
            Assert.False(string.IsNullOrWhiteSpace(down.GetProperty("message").GetString()));
        }
        finally
        {
            _fixture.Embedding.Reachable = true;
        }
    }

    [Fact]
    public async Task AdminReindex_FromLoopback_QueuesReadyDocuments()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var id = await TestApi.UploadAndWaitReadyAsync(client, "bulk.txt", UniqueText("term"));

        var response = await client.PostAsync("/api/admin/embeddings/reindex", null);

        // TestServer may report no remote address; a real Kestrel connection from localhost is loopback (checked in the E2E run).
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(result.GetProperty("queued").GetInt32() >= 1);

        var document = await TestApi.WaitForStatusAsync(client, id, "Ready");
        Assert.Equal("fake-embed", document.GetProperty("embeddingModel").GetString());
    }

    [Fact]
    public async Task EmbeddingDisabled_FinishesAtReadyWithoutVectorsAndRejectsBulkReindex()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var factory = _fixture.CreateApiWithoutEmbedding();
        using var client = factory.CreateClient();

        var status = await client.GetFromJsonAsync<JsonElement>("/api/system/embedding-status");
        Assert.False(status.GetProperty("enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("reachable").ValueKind);

        var id = await TestApi.UploadAndWaitReadyAsync(client, "plain.txt", UniqueText("deposit"));
        var document = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}");
        Assert.True(document.GetProperty("chunkCount").GetInt32() >= 1);
        Assert.Equal(0, document.GetProperty("embeddedChunkCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, document.GetProperty("embeddingModel").ValueKind);

        var chunks = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}/chunks");
        Assert.All(chunks.GetProperty("items").EnumerateArray(), chunk => Assert.Equal(0, chunk.GetProperty("embeddedModels").GetArrayLength()));

        using var scope = _fixture.CreateScope();
        Assert.Empty(await GetEmbeddingRowsAsync(scope, id));

        var reembed = await client.PostAsync("/api/admin/embeddings/reindex", null);
        Assert.Equal(HttpStatusCode.Conflict, reembed.StatusCode);
    }

    private static async Task<List<Domain.Entities.ChunkEmbedding>> GetEmbeddingRowsAsync(IServiceScope scope, Guid documentId)
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var chunkIds = await db.DocumentChunks.Where(chunk => chunk.DocumentId == documentId).Select(chunk => chunk.Id).ToListAsync();
        var store = scope.ServiceProvider.GetRequiredService<IChunkEmbeddingStore>();
        return (await store.GetByChunkIdsAsync(chunkIds)).Where(row => chunkIds.Contains(row.ChunkId)).ToList();
    }

    private static async Task<Guid> LastDocumentIdAsync(HttpClient client, string fileName)
    {
        var documents = await client.GetFromJsonAsync<JsonElement>("/api/documents");
        return documents.EnumerateArray()
            .Where(document => document.GetProperty("originalFileName").GetString() == fileName)
            .OrderByDescending(document => document.GetProperty("createdAtUtc").GetDateTimeOffset())
            .First()
            .GetProperty("id")
            .GetGuid();
    }
}
