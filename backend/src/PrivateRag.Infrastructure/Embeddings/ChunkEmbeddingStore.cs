namespace PrivateRag.Infrastructure.Embeddings;

using Npgsql;
using NpgsqlTypes;
using Pgvector;
using PrivateRag.Application.Embeddings;
using PrivateRag.Domain.Entities;

/// <summary>
/// Raw-SQL access to <c>chunk_embeddings</c>. Vectors travel in pgvector's binary format:
/// the data source is built with <c>UseVector()</c> (see <c>DependencyInjection</c>), so a
/// <see cref="Vector"/> parameter maps to the <c>vector</c> type.
/// </summary>
public sealed class ChunkEmbeddingStore : IChunkEmbeddingStore
{
    private const string SelectColumns =
        "SELECT id, chunk_id, model_id, dimensions, embedding, embedded_at FROM chunk_embeddings";

    private readonly NpgsqlDataSource _dataSource;

    public ChunkEmbeddingStore(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
    }

    public async Task AddRangeAsync(IReadOnlyList<ChunkEmbedding> embeddings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(embeddings);
        if (embeddings.Count == 0)
        {
            return;
        }

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var batch = new NpgsqlBatch(connection, transaction);

        foreach (var embedding in embeddings)
        {
            var command = new NpgsqlBatchCommand(
                "INSERT INTO chunk_embeddings (id, chunk_id, model_id, dimensions, embedding, embedded_at) " +
                "VALUES ($1, $2, $3, $4, $5, $6)");
            command.Parameters.Add(new NpgsqlParameter { Value = embedding.Id, NpgsqlDbType = NpgsqlDbType.Uuid });
            command.Parameters.Add(new NpgsqlParameter { Value = embedding.ChunkId, NpgsqlDbType = NpgsqlDbType.Uuid });
            command.Parameters.Add(new NpgsqlParameter { Value = embedding.ModelId, NpgsqlDbType = NpgsqlDbType.Varchar });
            command.Parameters.Add(new NpgsqlParameter { Value = embedding.Dimensions, NpgsqlDbType = NpgsqlDbType.Integer });
            command.Parameters.Add(new NpgsqlParameter { Value = ToVector(embedding.Embedding) });
            command.Parameters.Add(new NpgsqlParameter { Value = embedding.EmbeddedAt, NpgsqlDbType = NpgsqlDbType.TimestampTz });
            batch.BatchCommands.Add(command);
        }

        await batch.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ChunkEmbedding>> GetForChunkAsync(Guid chunkId, CancellationToken cancellationToken = default)
    {
        await using var command = _dataSource.CreateCommand($"{SelectColumns} WHERE chunk_id = $1 ORDER BY model_id");
        command.Parameters.Add(new NpgsqlParameter { Value = chunkId, NpgsqlDbType = NpgsqlDbType.Uuid });
        return await ReadAsync(command, cancellationToken);
    }

    public async Task<IReadOnlyList<ChunkEmbedding>> GetForModelAsync(string modelId, int skip, int take, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfNegative(take);

        await using var command = _dataSource.CreateCommand(
            $"{SelectColumns} WHERE model_id = $1 ORDER BY embedded_at, id OFFSET $2 LIMIT $3");
        command.Parameters.Add(new NpgsqlParameter { Value = modelId, NpgsqlDbType = NpgsqlDbType.Varchar });
        command.Parameters.Add(new NpgsqlParameter { Value = skip, NpgsqlDbType = NpgsqlDbType.Integer });
        command.Parameters.Add(new NpgsqlParameter { Value = take, NpgsqlDbType = NpgsqlDbType.Integer });
        return await ReadAsync(command, cancellationToken);
    }

    public async Task<IReadOnlyList<ChunkEmbedding>> GetByChunkIdsAsync(IReadOnlyCollection<Guid> chunkIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunkIds);
        if (chunkIds.Count == 0)
        {
            return [];
        }

        await using var command = _dataSource.CreateCommand($"{SelectColumns} WHERE chunk_id = ANY($1) ORDER BY chunk_id, model_id");
        command.Parameters.Add(new NpgsqlParameter { Value = chunkIds.ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
        return await ReadAsync(command, cancellationToken);
    }

    public async Task<IReadOnlyList<ChunkEmbedding>> GetForDocumentAsync(Guid documentId, string modelId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);

        await using var command = _dataSource.CreateCommand(
            $"SELECT e.id, e.chunk_id, e.model_id, e.dimensions, e.embedding, e.embedded_at FROM chunk_embeddings e " +
            "JOIN document_chunks c ON c.id = e.chunk_id " +
            "WHERE c.document_id = $1 AND e.model_id = $2 ORDER BY e.embedded_at DESC, e.id");
        command.Parameters.Add(new NpgsqlParameter { Value = documentId, NpgsqlDbType = NpgsqlDbType.Uuid });
        command.Parameters.Add(new NpgsqlParameter { Value = modelId, NpgsqlDbType = NpgsqlDbType.Varchar });
        return await ReadAsync(command, cancellationToken);
    }

    public async Task<int> DeleteForChunksAsync(IReadOnlyCollection<Guid> chunkIds, string modelId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunkIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        if (chunkIds.Count == 0)
        {
            return 0;
        }

        await using var command = _dataSource.CreateCommand("DELETE FROM chunk_embeddings WHERE chunk_id = ANY($1) AND model_id = $2");
        command.Parameters.Add(new NpgsqlParameter { Value = chunkIds.ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
        command.Parameters.Add(new NpgsqlParameter { Value = modelId, NpgsqlDbType = NpgsqlDbType.Varchar });
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ChunkEmbeddingHit>> SearchAsync(
        string modelId,
        IReadOnlyList<float> queryEmbedding,
        int limit,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentNullException.ThrowIfNull(queryEmbedding);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        await using var command = _dataSource.CreateCommand(
            "SELECT chunk_id, model_id, embedding <=> $1, embedding FROM chunk_embeddings " +
            "WHERE model_id = $2 ORDER BY embedding <=> $1 LIMIT $3");
        command.Parameters.Add(new NpgsqlParameter { Value = ToVector(queryEmbedding) });
        command.Parameters.Add(new NpgsqlParameter { Value = modelId, NpgsqlDbType = NpgsqlDbType.Varchar });
        command.Parameters.Add(new NpgsqlParameter { Value = limit, NpgsqlDbType = NpgsqlDbType.Integer });

        var hits = new List<ChunkEmbeddingHit>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            hits.Add(new ChunkEmbeddingHit(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetDouble(2),
                reader.GetFieldValue<Vector>(3).ToArray()));
        }

        return hits;
    }

    public async Task<int> DeleteForModelAsync(string modelId, CancellationToken cancellationToken = default)
    {
        await using var command = _dataSource.CreateCommand("DELETE FROM chunk_embeddings WHERE model_id = $1");
        command.Parameters.Add(new NpgsqlParameter { Value = modelId, NpgsqlDbType = NpgsqlDbType.Varchar });
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<IReadOnlyList<ChunkEmbedding>> ReadAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        var rows = new List<ChunkEmbedding>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(ChunkEmbedding.Restore(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.GetFieldValue<Vector>(4).ToArray(),
                reader.GetFieldValue<DateTimeOffset>(5)));
        }

        return rows;
    }

    private static Vector ToVector(IReadOnlyList<float> embedding)
    {
        if (embedding.Count != EmbeddingVector.Dimensions)
        {
            throw new ArgumentException(
                $"Embedding has {embedding.Count} dimensions; the column expects {EmbeddingVector.Dimensions}.",
                nameof(embedding));
        }

        for (var i = 0; i < embedding.Count; i++)
        {
            if (!float.IsFinite(embedding[i]))
            {
                throw new ArgumentException($"Embedding contains a non-finite value at index {i}.", nameof(embedding));
            }
        }

        var values = new float[embedding.Count];
        for (var i = 0; i < embedding.Count; i++)
        {
            values[i] = embedding[i];
        }

        return new Vector(values);
    }
}
