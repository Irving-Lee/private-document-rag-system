namespace PrivateRag.IntegrationTests;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PrivateRag.Application.Embeddings;
using PrivateRag.Domain.Entities;
using PrivateRag.Infrastructure.Persistence;

/// <summary>pgvector schema and the raw-SQL <see cref="IChunkEmbeddingStore"/> (Phase 4 step 3, Phase 5 full-text index).</summary>
[Collection(ApiCollection.Name)]
public sealed class PgvectorStorageTests
{
    private readonly ApiFixture _fixture;

    public PgvectorStorageTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Migration_CreatesVectorExtensionColumnAndHnswIndex()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var scope = _fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var extension = await db.Database
            .SqlQueryRaw<string>("SELECT extname AS \"Value\" FROM pg_extension WHERE extname = 'vector'")
            .ToListAsync();
        Assert.Single(extension);

        var columnType = await db.Database
            .SqlQueryRaw<string>(
                "SELECT format_type(atttypid, atttypmod) AS \"Value\" FROM pg_attribute " +
                "WHERE attrelid = 'chunk_embeddings'::regclass AND attname = 'embedding'")
            .SingleAsync();
        Assert.Equal("vector(1024)", columnType);

        var indexes = await db.Database
            .SqlQueryRaw<string>(
                "SELECT indexdef AS \"Value\" FROM pg_indexes WHERE tablename = 'chunk_embeddings'")
            .ToListAsync();
        var hnsw = Assert.Single(indexes, index => index.Contains("USING hnsw"));
        Assert.Contains("vector_cosine_ops", hnsw);
        Assert.Contains(indexes, index => index.Contains("ux_chunk_embeddings_chunk_id_model_id"));
        Assert.Contains(indexes, index => index.Contains("ix_chunk_embeddings_model_id"));

        var chunkColumns = await db.Database
            .SqlQueryRaw<string>(
                "SELECT column_name AS \"Value\" FROM information_schema.columns " +
                "WHERE table_name = 'document_chunks' AND column_name IN ('context_header', 'embedded_text_hash')")
            .ToListAsync();
        Assert.Equal(2, chunkColumns.Count);
    }

    [Fact]
    public async Task Chunks_StoreContextHeaderAndEmbeddedTextHash()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var text = "# Lease Agreement\n\n## Clause 1. Term\n\nThe lease runs for twelve months.\n";
        var response = await TestApi.UploadAsync(client, "lease.md", text, ("docType", "Lease"));
        response.EnsureSuccessStatusCode();
        var id = (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetGuid();
        await TestApi.WaitForStatusAsync(client, id, "Ready");

        using var scope = _fixture.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var chunk = await db.DocumentChunks.AsNoTracking().SingleAsync(c => c.DocumentId == id);

        // The chunk starts with the title heading, so its section path is just the title.
        Assert.Equal("lease (Lease) › Lease Agreement", chunk.ContextHeader);
        Assert.Equal(EmbeddedText.Hash(chunk.ContextHeader, chunk.TextContent), chunk.EmbeddedTextHash);

        await client.DeleteAsync($"/api/documents/{id}");
    }

    [Fact]
    public async Task FullTextSearch_GeneratedVectorIndexesSectionPathAndTextWithEnglishStemming()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var text = "# Lease Agreement\n\n## Clause 1. Pets\n\n" + string.Concat(Enumerable.Repeat("Tenants are paying a deposit of 500 euro. ", 40))
            + "\n\n## Clause 2. Subletting\n\n" + string.Concat(Enumerable.Repeat("The premises may not be let to anyone else. ", 40));
        var id = await TestApi.UploadAndWaitReadyAsync(client, "ftsearch.txt", text);

        try
        {
            using var scope = _fixture.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var index = await db.Database.SqlQueryRaw<string>(
                "SELECT indexdef AS \"Value\" FROM pg_indexes WHERE indexname = 'ix_document_chunks_search_vector'").ToListAsync();
            Assert.Contains("USING gin", Assert.Single(index));

            var column = await db.Database.SqlQueryRaw<string>(
                "SELECT format_type(atttypid, atttypmod) AS \"Value\" FROM pg_attribute " +
                "WHERE attrelid = 'document_chunks'::regclass AND attname = 'search_vector'").SingleAsync();
            Assert.Equal("tsvector", column);

            // The column is outside the EF model, so keyword search is raw SQL (as the search service will do).
            async Task<int> KeywordHits(string query) => await db.Database.SqlQueryRaw<int>(
                "SELECT count(*)::int AS \"Value\" FROM document_chunks WHERE document_id = {0} AND search_vector @@ websearch_to_tsquery('english', {1})",
                id,
                query).SingleAsync();

            Assert.InRange(await KeywordHits("deposits"), 1, 2);  // stemming: "deposit"; chunk overlap may repeat it
            Assert.InRange(await KeywordHits("subletting"), 1, 2); // from the section path
            Assert.InRange(await KeywordHits("\"500 euro\""), 1, 2); // phrase
            Assert.Equal(0, await KeywordHits("parking"));
        }
        finally
        {
            await client.DeleteAsync($"/api/documents/{id}");
        }
    }

    [Fact]
    public async Task Store_RoundTripsSearchesAndEnforcesConstraints()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var clause = " " + string.Concat(Enumerable.Repeat("The obligations of each party are described in this clause. ", 20));
        var text = "# Contract\n\n## Clause 1. Payment\n" + clause + "\n\n## Clause 2. Term\n" + clause + "\n\n## Clause 3. Renewal\n" + clause + "\n";
        var documentId = await TestApi.UploadAndWaitReadyAsync(client, "contract.md", text);

        var modelId = "test-model-" + Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        var first = Basis(0);
        var second = Blend(0, 0.8f, 1, 0.6f);
        var query = Blend(0, 1f, 1, 0.05f);

        try
        {
            using var scope = _fixture.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var store = scope.ServiceProvider.GetRequiredService<IChunkEmbeddingStore>();

            db.EmbeddingModels.Add(new EmbeddingModel(modelId, "test", 1024, "l2", now));
            await db.SaveChangesAsync();

            var chunkIds = await db.DocumentChunks.AsNoTracking()
                .Where(c => c.DocumentId == documentId)
                .OrderBy(c => c.ChunkIndex)
                .Select(c => c.Id)
                .ToListAsync();
            Assert.True(chunkIds.Count >= 2);

            await store.AddRangeAsync(
            [
                new ChunkEmbedding(chunkIds[0], modelId, first, now),
                new ChunkEmbedding(chunkIds[1], modelId, second, now),
            ]);

            // The fake embedding pipeline already stored a row for another model; pick the test model's.
            var row = Assert.Single(await store.GetForChunkAsync(chunkIds[0]), stored => stored.ModelId == modelId);
            Assert.Equal(first, row.Embedding);
            Assert.Equal(1024, row.Dimensions);
            Assert.Equal(modelId, row.ModelId);
            Assert.Equal(2, (await store.GetForModelAsync(modelId, 0, 10)).Count);

            var hits = await store.SearchAsync(modelId, query, 2);
            Assert.Equal(2, hits.Count);
            Assert.Equal(chunkIds[0], hits[0].ChunkId);
            Assert.Equal(chunkIds[1], hits[1].ChunkId);
            var expectedDistance = 1 - (1 / Math.Sqrt(1 + 0.05 * 0.05));
            Assert.Equal(expectedDistance, hits[0].CosineDistance, precision: 5);
            Assert.True(hits[0].CosineDistance <= hits[1].CosineDistance);
            Assert.Equal(first, hits[0].Embedding);

            var duplicate = await Assert.ThrowsAsync<PostgresException>(() =>
                store.AddRangeAsync([new ChunkEmbedding(chunkIds[0], modelId, first, now)]));
            Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);

            var orphan = await Assert.ThrowsAsync<PostgresException>(() =>
                store.AddRangeAsync([new ChunkEmbedding(Guid.NewGuid(), modelId, first, now)]));
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, orphan.SqlState);

            await Assert.ThrowsAsync<ArgumentException>(() =>
                store.AddRangeAsync([new ChunkEmbedding(chunkIds[0], modelId, new float[3], now)]));
        }
        finally
        {
            // Deleting the document cascades to its chunks and their embeddings.
            await client.DeleteAsync($"/api/documents/{documentId}");

            using var scope = _fixture.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var store = scope.ServiceProvider.GetRequiredService<IChunkEmbeddingStore>();
            Assert.Empty(await store.GetForModelAsync(modelId, 0, 10));
            await store.DeleteForModelAsync(modelId);
            await db.EmbeddingModels.Where(m => m.ModelId == modelId).ExecuteDeleteAsync();
        }
    }

    private static float[] Basis(int index)
    {
        var vector = new float[1024];
        vector[index] = 1f;
        return vector;
    }

    private static float[] Blend(int firstIndex, float firstWeight, int secondIndex, float secondWeight)
    {
        var vector = new float[1024];
        vector[firstIndex] = firstWeight;
        vector[secondIndex] = secondWeight;
        return vector;
    }
}
