namespace PrivateRag.Application.Search;

/// <summary>
/// One ranked candidate. <see cref="VectorDistance"/> (cosine distance, lower is closer)
/// is set on vector hits, <see cref="KeywordScore"/> (<c>ts_rank</c>) on keyword hits.
/// </summary>
public sealed record SearchCandidate(Guid ChunkId, double? VectorDistance, double? KeywordScore);

/// <summary>Display data for a chunk that survived fusion. Never includes the context header.</summary>
public sealed record SearchChunk(
    Guid ChunkId,
    Guid DocumentId,
    string DocumentName,
    string DocType,
    IReadOnlyList<string> Tags,
    DateOnly? DocumentDate,
    int ChunkIndex,
    int PageStart,
    int PageEnd,
    string? SectionPath,
    string Text);

/// <summary>
/// The two ranked lists of hybrid search plus the chunk lookup for the fused result
/// (ADR-0009). Only chunks of <c>Ready</c> documents are returned; filters apply to both
/// lists. Implemented with SQL in <c>PrivateRag.Infrastructure</c>.
/// </summary>
public interface ISearchCandidateSource
{
    /// <summary>Top chunks by ascending cosine distance with vectors of <paramref name="modelId"/>.</summary>
    Task<IReadOnlyList<SearchCandidate>> FindByVectorAsync(
        IReadOnlyList<float> queryEmbedding,
        string modelId,
        SearchFilters filters,
        int limit,
        CancellationToken cancellationToken = default);

    /// <summary>Top chunks by <c>ts_rank</c> of <c>websearch_to_tsquery</c> over the search vector.</summary>
    Task<IReadOnlyList<SearchCandidate>> FindByKeywordAsync(
        string query,
        SearchFilters filters,
        int limit,
        CancellationToken cancellationToken = default);

    /// <summary>Chunks (with their Ready document) by id; missing ids are simply absent.</summary>
    Task<IReadOnlyList<SearchChunk>> GetChunksAsync(
        IReadOnlyCollection<Guid> chunkIds,
        CancellationToken cancellationToken = default);
}
