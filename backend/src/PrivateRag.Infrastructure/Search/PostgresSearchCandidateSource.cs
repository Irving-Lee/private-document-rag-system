namespace PrivateRag.Infrastructure.Search;

using System.Globalization;
using System.Text;
using Npgsql;
using NpgsqlTypes;
using Pgvector;
using PrivateRag.Application.Embeddings;
using PrivateRag.Application.Search;
using PrivateRag.Domain.Enums;

/// <summary>
/// The two ranked lists of hybrid search (ADR-0009, D1/D3/D5) in raw SQL over
/// <c>document_chunks</c> (GIN full-text index), <c>chunk_embeddings</c> (HNSW cosine index)
/// and <c>documents</c>. Both sides see only <c>Ready</c> documents and the same filters.
/// </summary>
public sealed class PostgresSearchCandidateSource : ISearchCandidateSource
{
    private const string ReadyStatus = nameof(DocumentStatus.Ready);
    private const string DocumentAlias = "d";

    private readonly NpgsqlDataSource _dataSource;
    private readonly SearchOptions _options;

    public PostgresSearchCandidateSource(NpgsqlDataSource dataSource, SearchOptions options)
    {
        _dataSource = dataSource;
        _options = options;
    }

    public async Task<IReadOnlyList<SearchCandidate>> FindByVectorAsync(
        IReadOnlyList<float> queryEmbedding,
        string modelId,
        SearchFilters filters,
        int limit,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(queryEmbedding);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        ArgumentNullException.ThrowIfNull(filters);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        await using var command = _dataSource.CreateCommand();
        var sql = new StringBuilder(
            "SELECT e.chunk_id, e.embedding <=> $1 FROM chunk_embeddings e " +
            "JOIN document_chunks c ON c.id = e.chunk_id " +
            "JOIN documents d ON d.id = c.document_id " +
            "WHERE e.model_id = $2");
        command.Parameters.Add(VectorParameter(queryEmbedding));
        command.Parameters.Add(new NpgsqlParameter { Value = modelId, NpgsqlDbType = NpgsqlDbType.Varchar });
        AppendFilters(sql, command, filters);
        var limitIndex = AddLimit(command, limit);

        sql.Append($" ORDER BY e.embedding <=> $1 LIMIT ${limitIndex}");
        command.CommandText = sql.ToString();

        var hits = new List<SearchCandidate>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            hits.Add(new SearchCandidate(reader.GetGuid(0), reader.GetDouble(1), null));
        }

        return hits;
    }

    public async Task<IReadOnlyList<SearchCandidate>> FindByKeywordAsync(
        string query,
        SearchFilters filters,
        int limit,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        ArgumentNullException.ThrowIfNull(filters);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

        await using var command = _dataSource.CreateCommand();
        var sql = new StringBuilder(
            "WITH q AS (SELECT websearch_to_tsquery($1::regconfig, $2) AS query) " +
            "SELECT c.id, ts_rank(c.search_vector, q.query) FROM document_chunks c " +
            "JOIN documents d ON d.id = c.document_id " +
            "CROSS JOIN q WHERE c.search_vector @@ q.query");
        command.Parameters.Add(new NpgsqlParameter { Value = _options.KeywordLanguage, NpgsqlDbType = NpgsqlDbType.Text });
        command.Parameters.Add(new NpgsqlParameter { Value = query, NpgsqlDbType = NpgsqlDbType.Text });
        AppendFilters(sql, command, filters);
        var limitIndex = AddLimit(command, limit);

        // Ordering by the ts_rank expression keeps the CTE from being evaluated twice.
        sql.Append(" ORDER BY ts_rank(c.search_vector, q.query) DESC, c.id LIMIT $")
            .Append(limitIndex.ToString(CultureInfo.InvariantCulture));
        command.CommandText = sql.ToString();

        var hits = new List<SearchCandidate>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            hits.Add(new SearchCandidate(reader.GetGuid(0), null, reader.GetDouble(1)));
        }

        return hits;
    }

    public async Task<IReadOnlyList<SearchChunk>> GetChunksAsync(
        IReadOnlyCollection<Guid> chunkIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunkIds);
        if (chunkIds.Count == 0)
        {
            return [];
        }

        await using var command = _dataSource.CreateCommand(
            "SELECT c.id, c.document_id, d.original_file_name, d.doc_type, d.tags, d.document_date, " +
            "c.chunk_index, c.page_start, c.page_end, c.section_path, c.text_content " +
            "FROM document_chunks c JOIN documents d ON d.id = c.document_id " +
            $"WHERE c.id = ANY($1) AND d.status = '{ReadyStatus}'");
        command.Parameters.Add(new NpgsqlParameter
        {
            Value = chunkIds.ToArray(),
            NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid
        });

        var chunks = new List<SearchChunk>(chunkIds.Count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            chunks.Add(new SearchChunk(
                reader.GetGuid(0),
                reader.GetGuid(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetFieldValue<string[]>(4),
                reader.IsDBNull(5) ? null : reader.GetFieldValue<DateOnly>(5),
                reader.GetInt32(6),
                reader.GetInt32(7),
                reader.GetInt32(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.GetString(10)));
        }

        return chunks;
    }

    /// <summary>Adds the Ready-document condition and every set filter to the WHERE clause.</summary>
    private static void AppendFilters(StringBuilder sql, NpgsqlCommand command, SearchFilters filters)
    {
        sql.Append($" AND {DocumentAlias}.status = '{ReadyStatus}'");

        if (filters.DocTypes.Count > 0)
        {
            command.Parameters.Add(new NpgsqlParameter
            {
                Value = filters.DocTypes.ToArray(),
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text
            });
            sql.Append($" AND {DocumentAlias}.doc_type = ANY(${command.Parameters.Count})");
        }

        if (filters.Tags.Count > 0)
        {
            // Array overlap: a document matches when it has at least one of the requested tags.
            command.Parameters.Add(new NpgsqlParameter
            {
                Value = filters.Tags.ToArray(),
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text
            });
            sql.Append($" AND {DocumentAlias}.tags && ${command.Parameters.Count}::text[]");
        }

        if (filters.DocumentDateFrom is { } from)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = from, NpgsqlDbType = NpgsqlDbType.Date });
            sql.Append($" AND {DocumentAlias}.document_date >= ${command.Parameters.Count}");
        }

        if (filters.DocumentDateTo is { } to)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = to, NpgsqlDbType = NpgsqlDbType.Date });
            sql.Append($" AND {DocumentAlias}.document_date <= ${command.Parameters.Count}");
        }
    }

    private static int AddLimit(NpgsqlCommand command, int limit)
    {
        command.Parameters.Add(new NpgsqlParameter { Value = limit, NpgsqlDbType = NpgsqlDbType.Integer });
        return command.Parameters.Count;
    }

    private static NpgsqlParameter VectorParameter(IReadOnlyList<float> embedding)
    {
        if (embedding.Count != EmbeddingVector.Dimensions)
        {
            throw new ArgumentException(
                $"Query embedding has {embedding.Count} dimensions; the column expects {EmbeddingVector.Dimensions}.",
                nameof(embedding));
        }

        var values = new float[embedding.Count];
        for (var i = 0; i < embedding.Count; i++)
        {
            if (!float.IsFinite(embedding[i]))
            {
                throw new ArgumentException($"Query embedding contains a non-finite value at index {i}.", nameof(embedding));
            }

            values[i] = embedding[i];
        }

        return new NpgsqlParameter { Value = new Vector(values) };
    }
}
