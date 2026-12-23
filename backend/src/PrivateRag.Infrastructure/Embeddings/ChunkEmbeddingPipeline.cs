namespace PrivateRag.Infrastructure.Embeddings;

using Microsoft.Extensions.Options;
using PrivateRag.Application.Embeddings;
using PrivateRag.Domain.Entities;

/// <summary>A freshly built chunk and, when reindexing, a vector that can be reused for it.</summary>
public sealed record PendingChunk(DocumentChunk Chunk, float[]? ReusedVector);

/// <summary>
/// The embedding stage of the ingestion pipeline (work items 5.1–5.4). Loads the vectors of
/// chunks that will be rebuilt, reuses them when the embedded text is unchanged, embeds the
/// rest in <see cref="EmbeddingOptions.BatchSize"/> batches and stores every vector. Vectors are
/// written only after the model returned them; a provider failure propagates as
/// <see cref="EmbeddingProviderException"/> and the caller decides what happens next.
/// </summary>
public sealed class ChunkEmbeddingPipeline
{
    private readonly IEmbeddingModel _model;
    private readonly IChunkEmbeddingStore _store;
    private readonly IEmbeddingModelRegistry _registry;
    private readonly EmbeddingOptions _options;

    public ChunkEmbeddingPipeline(
        IEmbeddingModel model,
        IChunkEmbeddingStore store,
        IEmbeddingModelRegistry registry,
        IOptions<EmbeddingOptions> options)
    {
        _model = model;
        _store = store;
        _registry = registry;
        _options = options.Value;
        _options.Validate();
    }

    public string ModelId => _model.ModelId;

    public string Provider => _model.Provider;

    /// <summary>True when the configured provider is a cloud service (Gemini).</summary>
    public bool IsCloud => _options.IsGemini;

    /// <summary>
    /// Vectors of the document's current chunks for the configured model, keyed by embedded
    /// text hash. Must be called before the old chunks are replaced (deleting them cascades).
    /// </summary>
    public async Task<IReadOnlyDictionary<string, float[]>> LoadReusableVectorsAsync(
        Guid documentId,
        IReadOnlyCollection<DocumentChunk> existingChunks,
        CancellationToken cancellationToken = default)
    {
        if (existingChunks.Count == 0)
        {
            return new Dictionary<string, float[]>();
        }

        var stored = await _store.GetForDocumentAsync(documentId, ModelId, cancellationToken);

        var reusable = new Dictionary<string, float[]>(StringComparer.Ordinal);
        foreach (var embedding in stored)
        {
            var chunk = existingChunks.FirstOrDefault(c => c.Id == embedding.ChunkId);
            if (chunk is null)
            {
                continue;
            }

            reusable.TryAdd(HashOf(chunk), embedding.Embedding);
        }

        return reusable;
    }

    /// <summary>
    /// Stores reused vectors and embeds the remaining chunks. <paramref name="onProgress"/> is
    /// called with (embedded so far, total) after each batch. Returns the number of vectors stored.
    /// </summary>
    public async Task<int> EmbedAsync(
        IReadOnlyList<PendingChunk> chunks,
        Func<int, int, Task> onProgress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        ArgumentNullException.ThrowIfNull(onProgress);

        if (chunks.Count == 0)
        {
            return 0;
        }

        await _registry.EnsureRegisteredAsync(_model, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var reused = chunks.Where(chunk => chunk.ReusedVector is not null).ToList();
        if (reused.Count > 0)
        {
            await _store.AddRangeAsync(
                reused.Select(chunk => new ChunkEmbedding(chunk.Chunk.Id, ModelId, chunk.ReusedVector!, now)).ToList(),
                cancellationToken);
        }

        var embedded = reused.Count;
        await onProgress(embedded, chunks.Count);

        var missing = chunks.Where(chunk => chunk.ReusedVector is null).ToList();
        for (var offset = 0; offset < missing.Count; offset += _options.BatchSize)
        {
            var batch = missing.Skip(offset).Take(_options.BatchSize).ToList();
            var inputs = batch.Select(chunk => EmbeddedText.Compose(chunk.Chunk.ContextHeader, chunk.Chunk.TextContent)).ToList();

            var vectors = await _model.EmbedAsync(inputs, EmbeddingPurpose.Document, cancellationToken);

            var batchNow = DateTimeOffset.UtcNow;
            await _store.AddRangeAsync(
                batch.Select((chunk, index) => new ChunkEmbedding(chunk.Chunk.Id, ModelId, vectors[index], batchNow)).ToList(),
                cancellationToken);

            embedded += batch.Count;
            await onProgress(embedded, chunks.Count);
        }

        return embedded;
    }

    private static string HashOf(DocumentChunk chunk) =>
        chunk.EmbeddedTextHash ?? EmbeddedText.Hash(chunk.ContextHeader, chunk.TextContent);
}
