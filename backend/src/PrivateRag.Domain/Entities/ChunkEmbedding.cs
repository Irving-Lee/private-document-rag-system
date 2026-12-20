namespace PrivateRag.Domain.Entities;

/// <summary>
/// The embedding of one chunk under one model. Vectors for several models are kept side
/// by side so they can be compared and a model switch does not destroy the old index
/// (ADR-0008, D4). Rows are read and written by <c>ChunkEmbeddingStore</c> with SQL, not
/// through EF Core, because EF Core has no pgvector type mapping.
/// </summary>
public sealed class ChunkEmbedding
{
    private ChunkEmbedding()
    {
    }

    public ChunkEmbedding(Guid chunkId, string modelId, IReadOnlyList<float> embedding, DateTimeOffset embeddedAt)
    {
        if (chunkId == Guid.Empty)
        {
            throw new ArgumentException("Chunk id cannot be empty.", nameof(chunkId));
        }

        if (string.IsNullOrWhiteSpace(modelId))
        {
            throw new ArgumentException("Model id cannot be empty.", nameof(modelId));
        }

        ArgumentNullException.ThrowIfNull(embedding);

        if (embedding.Count == 0)
        {
            throw new ArgumentException("Embedding cannot be empty.", nameof(embedding));
        }

        for (var i = 0; i < embedding.Count; i++)
        {
            if (!float.IsFinite(embedding[i]))
            {
                throw new ArgumentException($"Embedding contains a non-finite value at index {i}.", nameof(embedding));
            }
        }

        Id = Guid.NewGuid();
        ChunkId = chunkId;
        ModelId = modelId;
        Dimensions = embedding.Count;
        Embedding = embedding.ToArray();
        EmbeddedAt = embeddedAt;
    }

    public Guid Id { get; private set; }

    /// <summary>Rebuilds an instance from a stored row (used by the SQL store).</summary>
    public static ChunkEmbedding Restore(
        Guid id,
        Guid chunkId,
        string modelId,
        int dimensions,
        float[] embedding,
        DateTimeOffset embeddedAt)
    {
        var entity = new ChunkEmbedding(chunkId, modelId, embedding, embeddedAt);
        entity.Id = id;
        if (entity.Dimensions != dimensions)
        {
            throw new InvalidOperationException(
                $"Stored dimensions ({dimensions}) do not match the embedding length ({entity.Dimensions}).");
        }

        return entity;
    }

    public Guid ChunkId { get; private set; }

    public string ModelId { get; private set; } = string.Empty;

    public int Dimensions { get; private set; }

    /// <summary>Stored as a pgvector <c>vector(1024)</c> column.</summary>
    public float[] Embedding { get; private set; } = [];

    public DateTimeOffset EmbeddedAt { get; private set; }
}
