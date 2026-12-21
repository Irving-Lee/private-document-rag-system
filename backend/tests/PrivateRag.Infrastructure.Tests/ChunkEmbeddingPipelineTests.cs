namespace PrivateRag.Infrastructure.Tests;

using Microsoft.Extensions.Options;
using PrivateRag.Application.Embeddings;
using PrivateRag.Domain.Entities;
using PrivateRag.Infrastructure.Embeddings;
using PrivateRag.TestSupport;

/// <summary>Embedding stage logic (work items 5.2–5.4): reuse by text hash, batching, progress, failures.</summary>
public sealed class ChunkEmbeddingPipelineTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task EmbedAsync_SplitsIntoBatchesAndReportsProgress()
    {
        var model = new FakeEmbeddingModel();
        var store = new InMemoryEmbeddingStore();
        var registry = new RecordingRegistry();
        var pipeline = Create(model, store, registry, batchSize: 2);
        var documentId = Guid.NewGuid();
        var chunks = Enumerable.Range(0, 5).Select(index => Pending(documentId, index)).ToList();
        var progress = new List<(int Done, int Total)>();

        var stored = await pipeline.EmbedAsync(chunks, (done, total) => { progress.Add((done, total)); return Task.CompletedTask; });

        Assert.Equal(5, stored);
        Assert.Equal([2, 2, 1], model.Batches.Select(batch => batch.Count));
        Assert.Equal([(0, 5), (2, 5), (4, 5), (5, 5)], progress);
        Assert.Equal(5, store.Rows.Count);
        Assert.All(store.Rows, row => Assert.Equal("fake-embed", row.ModelId));
        Assert.Equal(1, registry.Calls);
    }

    [Fact]
    public async Task EmbedAsync_SendsHeaderAndTextAsTheEmbeddedInput()
    {
        var model = new FakeEmbeddingModel();
        var pipeline = Create(model, new InMemoryEmbeddingStore(), new RecordingRegistry());
        var chunk = new DocumentChunk(Guid.NewGuid(), 0, "The tenant shall pay rent.", 0, 26, 1, 1, Now, contextHeader: "lease (Lease) › Clause 3");

        await pipeline.EmbedAsync([new PendingChunk(chunk, null)], (_, _) => Task.CompletedTask);

        var input = Assert.Single(Assert.Single(model.Batches));
        Assert.Equal("lease (Lease) › Clause 3\n\nThe tenant shall pay rent.", input);
    }

    [Fact]
    public async Task EmbedAsync_ReusesVectorsWithoutCallingTheModel()
    {
        var model = new FakeEmbeddingModel();
        var store = new InMemoryEmbeddingStore();
        var pipeline = Create(model, store, new RecordingRegistry());
        var chunk = Pending(Guid.NewGuid(), 0);
        var vector = model.Embed("precomputed");

        var stored = await pipeline.EmbedAsync([new PendingChunk(chunk.Chunk, vector)], (_, _) => Task.CompletedTask);

        Assert.Equal(1, stored);
        Assert.Equal(0, model.CallCount);
        Assert.Equal(vector, Assert.Single(store.Rows).Embedding);
    }

    [Fact]
    public async Task EmbedAsync_EmptyList_DoesNothing()
    {
        var model = new FakeEmbeddingModel();
        var registry = new RecordingRegistry();
        var pipeline = Create(model, new InMemoryEmbeddingStore(), registry);

        Assert.Equal(0, await pipeline.EmbedAsync([], (_, _) => Task.CompletedTask));
        Assert.Equal(0, model.CallCount);
        Assert.Equal(0, registry.Calls);
    }

    [Fact]
    public async Task EmbedAsync_ProviderFailure_PropagatesAndStoresNoRowsForTheFailedBatch()
    {
        var model = new FakeEmbeddingModel { FailOnCall = call => call == 2 ? new EmbeddingProviderException("provider down", isTransient: true) : null };
        var store = new InMemoryEmbeddingStore();
        var pipeline = Create(model, store, new RecordingRegistry(), batchSize: 2);
        var documentId = Guid.NewGuid();
        var chunks = Enumerable.Range(0, 4).Select(index => Pending(documentId, index)).ToList();

        var exception = await Assert.ThrowsAsync<EmbeddingProviderException>(
            () => pipeline.EmbedAsync(chunks, (_, _) => Task.CompletedTask));

        Assert.True(exception.IsTransient);
        Assert.Equal(2, store.Rows.Count); // only the first batch
    }

    [Fact]
    public async Task LoadReusableVectorsAsync_KeysVectorsByHashOfExistingChunksForThisModel()
    {
        var model = new FakeEmbeddingModel();
        var store = new InMemoryEmbeddingStore();
        var pipeline = Create(model, store, new RecordingRegistry());
        var documentId = Guid.NewGuid();

        var unchanged = Pending(documentId, 0);
        var otherModel = Pending(documentId, 1);
        var vector = model.Embed(unchanged.Chunk.TextContent);
        await store.AddRangeAsync([
            new ChunkEmbedding(unchanged.Chunk.Id, "fake-embed", vector, Now),
            new ChunkEmbedding(otherModel.Chunk.Id, "some-other-model", model.Embed("x"), Now)
        ]);

        var reusable = await pipeline.LoadReusableVectorsAsync(documentId, [unchanged.Chunk, otherModel.Chunk]);

        var entry = Assert.Single(reusable);
        Assert.Equal(unchanged.Chunk.EmbeddedTextHash, entry.Key);
        Assert.Equal(vector, entry.Value);
    }

    [Fact]
    public async Task LoadReusableVectorsAsync_WithoutExistingChunks_SkipsTheQuery()
    {
        var store = new InMemoryEmbeddingStore();
        var pipeline = Create(new FakeEmbeddingModel(), store, new RecordingRegistry());

        Assert.Empty(await pipeline.LoadReusableVectorsAsync(Guid.NewGuid(), []));
        Assert.Equal(0, store.Queries);
    }

    private static ChunkEmbeddingPipeline Create(FakeEmbeddingModel model, InMemoryEmbeddingStore store, RecordingRegistry registry, int batchSize = 32) =>
        new(model, store, registry, Options.Create(new EmbeddingOptions
        {
            Enabled = true,
            Provider = EmbeddingOptions.OllamaProvider,
            Model = "fake-embed",
            BatchSize = batchSize
        }));

    private static PendingChunk Pending(Guid documentId, int index)
    {
        var text = $"Clause {index} says the rent is due on the first day. " + new string('x', index * 10 + 5);
        var header = $"lease (Lease) › Clause {index}";
        var chunk = new DocumentChunk(documentId, index, text, index * 100, index * 100 + text.Length, 1, 1, Now, header, text.Length / 4, header);
        chunk.RecordEmbeddedTextHash(EmbeddedText.Hash(header, text));
        return new PendingChunk(chunk, null);
    }

    private sealed class RecordingRegistry : IEmbeddingModelRegistry
    {
        public int Calls { get; private set; }

        public Task EnsureRegisteredAsync(IEmbeddingModel model, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryEmbeddingStore : IChunkEmbeddingStore
    {
        public List<ChunkEmbedding> Rows { get; } = [];

        public int Queries { get; private set; }

        public Task AddRangeAsync(IReadOnlyList<ChunkEmbedding> embeddings, CancellationToken cancellationToken = default)
        {
            Rows.AddRange(embeddings);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ChunkEmbedding>> GetForChunkAsync(Guid chunkId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ChunkEmbedding>>(Rows.Where(row => row.ChunkId == chunkId).ToList());

        public Task<IReadOnlyList<ChunkEmbedding>> GetForModelAsync(string modelId, int skip, int take, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ChunkEmbedding>>(Rows.Where(row => row.ModelId == modelId).Skip(skip).Take(take).ToList());

        public Task<IReadOnlyList<ChunkEmbedding>> GetByChunkIdsAsync(IReadOnlyCollection<Guid> chunkIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ChunkEmbedding>>(Rows.Where(row => chunkIds.Contains(row.ChunkId)).ToList());

        public Task<IReadOnlyList<ChunkEmbedding>> GetForDocumentAsync(Guid documentId, string modelId, CancellationToken cancellationToken = default)
        {
            Queries++;
            return Task.FromResult<IReadOnlyList<ChunkEmbedding>>(Rows.Where(row => row.ModelId == modelId).ToList());
        }

        public Task<int> DeleteForChunksAsync(IReadOnlyCollection<Guid> chunkIds, string modelId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Rows.RemoveAll(row => chunkIds.Contains(row.ChunkId) && row.ModelId == modelId));

        public Task<IReadOnlyList<ChunkEmbeddingHit>> SearchAsync(string modelId, IReadOnlyList<float> queryEmbedding, int limit, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> DeleteForModelAsync(string modelId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Rows.RemoveAll(row => row.ModelId == modelId));
    }
}
