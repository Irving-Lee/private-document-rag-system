namespace PrivateRag.Application.Search;

using System.Diagnostics;
using PrivateRag.Application.Embeddings;

/// <summary>Hybrid search entry point used by the API (work item 5.1).</summary>
public interface ISearchService
{
    /// <summary>Throws <see cref="SearchValidationException"/> for invalid input; never fails because of the embedding provider.</summary>
    Task<SearchResponseDto> SearchAsync(SearchRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Hybrid search (ADR-0009): embeds the query, ranks chunks by vector distance and by
/// <c>ts_rank</c>, fuses both lists with RRF and adds display data and snippets. When the
/// query cannot be embedded the keyword list alone is returned with <c>mode: "keyword"</c>.
/// </summary>
public sealed class SearchService : ISearchService
{
    public const string DisabledNotice = "Semantic search is disabled. Showing keyword results only.";
    public const string UnavailableNotice =
        "Semantic search is unavailable because the embedding provider did not respond. Showing keyword results only.";

    private readonly ISearchCandidateSource _source;
    private readonly IQueryEmbedder _queryEmbedder;
    private readonly SearchOptions _options;

    public SearchService(ISearchCandidateSource source, IQueryEmbedder queryEmbedder, SearchOptions options)
    {
        _source = source;
        _queryEmbedder = queryEmbedder;
        _options = options;
    }

    public async Task<SearchResponseDto> SearchAsync(SearchRequest request, CancellationToken cancellationToken = default)
    {
        var search = SearchValidator.Validate(request, _options);
        var stopwatch = Stopwatch.StartNew();

        var embedding = await _queryEmbedder.TryEmbedAsync(search.Query, cancellationToken);

        IReadOnlyList<SearchCandidate> vectorHits = embedding.Vector is { } queryVector
            ? await _source.FindByVectorAsync(queryVector, _queryEmbedder.ModelId, search.Filters, _options.VectorCandidates, cancellationToken)
            : [];

        var keywordHits = await _source.FindByKeywordAsync(search.Query, search.Filters, _options.KeywordCandidates, cancellationToken);

        var fused = ReciprocalRankFusion.Fuse(
            vectorHits.Select(hit => hit.ChunkId).ToList(),
            keywordHits.Select(hit => hit.ChunkId).ToList(),
            _options.RrfK,
            search.Top);

        var chunks = fused.Count == 0
            ? []
            : await _source.GetChunksAsync(fused.Select(hit => hit.ChunkId).ToList(), cancellationToken);
        var chunksById = chunks.ToDictionary(chunk => chunk.ChunkId);
        var vectorById = vectorHits.ToDictionary(hit => hit.ChunkId);
        var keywordById = keywordHits.ToDictionary(hit => hit.ChunkId);

        var results = new List<SearchResultItemDto>(fused.Count);
        foreach (var hit in fused)
        {
            // A chunk deleted between ranking and lookup is skipped rather than failing the search.
            if (!chunksById.TryGetValue(hit.ChunkId, out var chunk))
            {
                continue;
            }

            vectorById.TryGetValue(hit.ChunkId, out var vector);
            keywordById.TryGetValue(hit.ChunkId, out var keyword);

            results.Add(new SearchResultItemDto(
                chunk.ChunkId,
                chunk.DocumentId,
                chunk.DocumentName,
                chunk.DocType,
                chunk.Tags,
                chunk.DocumentDate,
                chunk.ChunkIndex,
                chunk.PageStart,
                chunk.PageEnd,
                chunk.SectionPath,
                chunk.Text,
                SnippetBuilder.Build(chunk.Text, search.Query, _options.SnippetLength),
                hit.MatchMode,
                Math.Round(hit.Score, 6),
                hit.VectorRank,
                hit.KeywordRank,
                vector?.VectorDistance,
                keyword?.KeywordScore));
        }

        stopwatch.Stop();

        var (mode, notice) = embedding.Status switch
        {
            QueryEmbeddingStatus.Success => (SearchModes.Hybrid, (string?)null),
            QueryEmbeddingStatus.Disabled => (SearchModes.Keyword, DisabledNotice),
            _ => (SearchModes.Keyword, UnavailableNotice)
        };

        return new SearchResponseDto(mode, notice, stopwatch.ElapsedMilliseconds, results);
    }
}
