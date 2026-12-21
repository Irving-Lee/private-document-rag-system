namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Embeddings;
using PrivateRag.Application.Search;

/// <summary>Work items 4.4, 4.6 and 3.2: fusion, mapping, filters and keyword-only fallback.</summary>
public sealed class SearchServiceTests
{
    private static readonly Guid A = new("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = new("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = new("00000000-0000-0000-0000-00000000000c");

    private readonly FakeCandidateSource _source = new();
    private readonly FakeQueryEmbedder _embedder = new();
    private readonly SearchOptions _options = new();

    private SearchService Service() => new(_source, _embedder, _options);

    [Fact]
    public async Task Hybrid_mode_fuses_both_lists_with_scores_and_snippets()
    {
        _source.VectorHits = [new(A, 0.10, null), new(B, 0.20, null)];
        _source.KeywordHits = [new(B, null, 0.50), new(C, null, 0.25)];
        _source.Chunks = [Chunk(A), Chunk(B), Chunk(C)];

        var response = await Service().SearchAsync(new SearchRequest("subletting"));

        Assert.Equal(SearchModes.Hybrid, response.Mode);
        Assert.Null(response.Notice);
        Assert.True(response.TookMs >= 0);
        Assert.Equal([B, A, C], response.Results.Select(r => r.ChunkId));

        var both = response.Results[0];
        Assert.Equal(SearchMatchModes.Both, both.MatchMode);
        Assert.Equal(2, both.VectorRank);
        Assert.Equal(1, both.KeywordRank);
        Assert.Equal(0.20, both.VectorDistance);
        Assert.Equal(0.50, both.KeywordScore);
        Assert.Equal(Math.Round(1.0 / 62 + 1.0 / 61, 6), both.Score);

        var vectorOnly = response.Results[1];
        Assert.Equal(SearchMatchModes.Vector, vectorOnly.MatchMode);
        Assert.Null(vectorOnly.KeywordScore);

        var keywordOnly = response.Results[2];
        Assert.Equal(SearchMatchModes.Keyword, keywordOnly.MatchMode);
        Assert.Null(keywordOnly.VectorRank);
    }

    [Fact]
    public async Task Results_carry_document_and_location_data_but_never_the_context_header()
    {
        _source.KeywordHits = [new(A, null, 1.0)];
        _source.Chunks = [Chunk(A)];

        var result = Assert.Single((await Service().SearchAsync(new SearchRequest("subletting"))).Results);

        Assert.Equal("Lease Agreement.pdf", result.DocumentName);
        Assert.Equal("Lease", result.DocType);
        Assert.Equal(["home"], result.Tags);
        Assert.Equal(new DateOnly(2024, 1, 15), result.DocumentDate);
        Assert.Equal(3, result.ChunkIndex);
        Assert.Equal(2, result.PageStart);
        Assert.Equal(3, result.PageEnd);
        Assert.Equal("Lease Agreement › Clause 12. Subletting", result.SectionPath);
        Assert.Equal(FakeCandidateSource.ChunkText, result.Text);
        Assert.StartsWith("…", result.Snippet);
        Assert.Contains("Subletting needs", result.Snippet);
    }

    [Fact]
    public async Task The_query_is_embedded_and_the_model_id_is_passed_to_the_vector_side()
    {
        _embedder.ModelId = "bge-m3";
        _source.Chunks = [Chunk(A)];
        _source.KeywordHits = [new(A, null, 1.0)];

        await Service().SearchAsync(new SearchRequest("rent"));

        Assert.Equal(["rent"], _embedder.Queries);
        var call = Assert.Single(_source.VectorCalls);
        Assert.Equal("bge-m3", call.ModelId);
        Assert.Equal(_options.VectorCandidates, call.Limit);
        Assert.Same(_embedder.Vector, call.Embedding);
        Assert.Equal(_options.KeywordCandidates, _source.KeywordCalls.Single().Limit);
    }

    [Fact]
    public async Task Disabled_embedding_skips_the_vector_side_and_explains_it()
    {
        _embedder.Result = QueryEmbeddingResult.Disabled;
        _source.KeywordHits = [new(A, null, 0.3)];
        _source.Chunks = [Chunk(A)];

        var response = await Service().SearchAsync(new SearchRequest("rent"));

        Assert.Equal(SearchModes.Keyword, response.Mode);
        Assert.Equal(SearchService.DisabledNotice, response.Notice);
        Assert.Empty(_source.VectorCalls);
        Assert.Equal(SearchMatchModes.Keyword, Assert.Single(response.Results).MatchMode);
    }

    [Fact]
    public async Task Unavailable_provider_degrades_to_keyword_results()
    {
        _embedder.Result = QueryEmbeddingResult.Unavailable;
        _source.KeywordHits = [new(A, null, 0.3)];
        _source.Chunks = [Chunk(A)];

        var response = await Service().SearchAsync(new SearchRequest("rent"));

        Assert.Equal(SearchModes.Keyword, response.Mode);
        Assert.Equal(SearchService.UnavailableNotice, response.Notice);
        Assert.Empty(_source.VectorCalls);
        Assert.Single(response.Results);
    }

    [Fact]
    public async Task Top_limits_the_result_and_the_chunk_lookup()
    {
        _source.VectorHits = [new(A, 0.1, null), new(B, 0.2, null), new(C, 0.3, null)];
        _source.Chunks = [Chunk(A), Chunk(B), Chunk(C)];

        var response = await Service().SearchAsync(new SearchRequest("rent", Top: 2));

        Assert.Equal([A, B], response.Results.Select(r => r.ChunkId));
        Assert.Equal([A, B], _source.ChunkLookups.Single().Order());
    }

    [Fact]
    public async Task Filters_reach_both_sides_normalized()
    {
        var from = new DateOnly(2023, 1, 1);

        await Service().SearchAsync(new SearchRequest(
            "rent",
            DocTypes: ["lease"],
            Tags: [" housing "],
            DocumentDateFrom: from));

        foreach (var filters in new[] { _source.VectorCalls.Single().Filters, _source.KeywordCalls.Single().Filters })
        {
            Assert.Equal(["Lease"], filters.DocTypes);
            Assert.Equal(["housing"], filters.Tags);
            Assert.Equal(from, filters.DocumentDateFrom);
            Assert.Null(filters.DocumentDateTo);
        }
    }

    [Fact]
    public async Task Chunks_deleted_between_ranking_and_lookup_are_skipped()
    {
        _source.KeywordHits = [new(A, null, 0.5), new(B, null, 0.4)];
        _source.Chunks = [Chunk(B)];

        var response = await Service().SearchAsync(new SearchRequest("rent"));

        Assert.Equal(B, Assert.Single(response.Results).ChunkId);
    }

    [Fact]
    public async Task No_candidates_means_no_chunk_lookup_and_an_empty_result()
    {
        var response = await Service().SearchAsync(new SearchRequest("nothing matches"));

        Assert.Empty(response.Results);
        Assert.Empty(_source.ChunkLookups);
        Assert.Equal(SearchModes.Hybrid, response.Mode);
    }

    [Fact]
    public async Task Invalid_input_fails_before_any_work()
    {
        await Assert.ThrowsAsync<SearchValidationException>(() => Service().SearchAsync(new SearchRequest("  ")));

        Assert.Empty(_embedder.Queries);
        Assert.Empty(_source.KeywordCalls);
    }

    private static SearchChunk Chunk(Guid id) => new(
        id,
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        "Lease Agreement.pdf",
        "Lease",
        ["home"],
        new DateOnly(2024, 1, 15),
        3,
        2,
        3,
        "Lease Agreement › Clause 12. Subletting",
        FakeCandidateSource.ChunkText);

    private sealed class FakeQueryEmbedder : IQueryEmbedder
    {
        public bool IsEnabled => Result.Status != QueryEmbeddingStatus.Disabled;

        public string ModelId { get; set; } = "fake-embed";

        public QueryEmbeddingResult Result { get; set; } =
            QueryEmbeddingResult.Success(Enumerable.Repeat(0.1f, 1024).ToArray());

        public float[] Vector => Result.Vector!;

        public List<string> Queries { get; } = [];

        public Task<QueryEmbeddingResult> TryEmbedAsync(string query, CancellationToken cancellationToken = default)
        {
            Queries.Add(query);
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeCandidateSource : ISearchCandidateSource
    {
        public static readonly string ChunkText =
            string.Join(' ', Enumerable.Repeat("The tenant keeps the premises clean.", 20)) +
            " Subletting needs the landlord's consent.";

        public IReadOnlyList<SearchCandidate> VectorHits { get; set; } = [];

        public IReadOnlyList<SearchCandidate> KeywordHits { get; set; } = [];

        public IReadOnlyList<SearchChunk> Chunks { get; set; } = [];

        public List<(IReadOnlyList<float> Embedding, string ModelId, SearchFilters Filters, int Limit)> VectorCalls { get; } = [];

        public List<(string Query, SearchFilters Filters, int Limit)> KeywordCalls { get; } = [];

        public List<List<Guid>> ChunkLookups { get; } = [];

        public Task<IReadOnlyList<SearchCandidate>> FindByVectorAsync(
            IReadOnlyList<float> queryEmbedding,
            string modelId,
            SearchFilters filters,
            int limit,
            CancellationToken cancellationToken = default)
        {
            VectorCalls.Add((queryEmbedding, modelId, filters, limit));
            return Task.FromResult(VectorHits);
        }

        public Task<IReadOnlyList<SearchCandidate>> FindByKeywordAsync(
            string query,
            SearchFilters filters,
            int limit,
            CancellationToken cancellationToken = default)
        {
            KeywordCalls.Add((query, filters, limit));
            return Task.FromResult(KeywordHits);
        }

        public Task<IReadOnlyList<SearchChunk>> GetChunksAsync(
            IReadOnlyCollection<Guid> chunkIds,
            CancellationToken cancellationToken = default)
        {
            ChunkLookups.Add(chunkIds.ToList());
            return Task.FromResult<IReadOnlyList<SearchChunk>>(Chunks.Where(chunk => chunkIds.Contains(chunk.ChunkId)).ToList());
        }
    }
}
