namespace PrivateRag.Application.Embeddings;

using PrivateRag.Domain.Entities;

/// <summary>Fixed facts about the <c>chunk_embeddings.embedding</c> column.</summary>
public static class EmbeddingVector
{
    /// <summary>pgvector's HNSW index supports at most 2 000 dimensions for <c>vector</c>.</summary>
    public const int Dimensions = 1024;

    public const string ColumnType = "vector(1024)";
}

/// <summary>One row of a nearest-neighbour search, ordered by ascending cosine distance.</summary>
public sealed record ChunkEmbeddingHit(Guid ChunkId, string ModelId, double CosineDistance, float[] Embedding);

/// <summary>
/// SQL access to <c>chunk_embeddings</c>. The table is not part of the EF Core model
/// because EF Core has no pgvector type mapping (ADR-0008, D4).
/// </summary>
public interface IChunkEmbeddingStore
{
    Task AddRangeAsync(IReadOnlyList<ChunkEmbedding> embeddings, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChunkEmbedding>> GetForChunkAsync(Guid chunkId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChunkEmbedding>> GetForModelAsync(string modelId, int skip, int take, CancellationToken cancellationToken = default);

    /// <summary>Every model's vector for the given chunks, for display ("embedded with").</summary>
    Task<IReadOnlyList<ChunkEmbedding>> GetByChunkIdsAsync(IReadOnlyCollection<Guid> chunkIds, CancellationToken cancellationToken = default);

    /// <summary>All stored vectors of one model for a document's chunks, for reuse on reindex.</summary>
    Task<IReadOnlyList<ChunkEmbedding>> GetForDocumentAsync(Guid documentId, string modelId, CancellationToken cancellationToken = default);

    /// <summary>Removes one model's vectors for the given chunks (used before re-embedding).</summary>
    Task<int> DeleteForChunksAsync(IReadOnlyCollection<Guid> chunkIds, string modelId, CancellationToken cancellationToken = default);

    /// <summary>Approximate nearest neighbours by cosine distance (<c>&lt;=&gt;</c>).</summary>
    Task<IReadOnlyList<ChunkEmbeddingHit>> SearchAsync(
        string modelId,
        IReadOnlyList<float> queryEmbedding,
        int limit,
        CancellationToken cancellationToken = default);

    Task<int> DeleteForModelAsync(string modelId, CancellationToken cancellationToken = default);
}
