namespace PrivateRag.Api.Controllers;

using Microsoft.AspNetCore.Mvc;
using PrivateRag.Application.Embeddings;
using PrivateRag.Application.Search;

/// <summary>Hybrid search (Phase 5, ADR-0009).</summary>
[ApiController]
[Route("api/search")]
public sealed class SearchController : ControllerBase
{
    private readonly ISearchService _searchService;
    private readonly IQueryEmbedder _queryEmbedder;
    private readonly SearchOptions _options;
    private readonly ILogger<SearchController> _logger;

    public SearchController(
        ISearchService searchService,
        IQueryEmbedder queryEmbedder,
        SearchOptions options,
        ILogger<SearchController> logger)
    {
        _searchService = searchService;
        _queryEmbedder = queryEmbedder;
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// Ranks chunks of Ready documents for a query. 400 with ProblemDetails for invalid
    /// input; never 500 because of the embedding provider (the response falls back to
    /// <c>mode: "keyword"</c> with a notice).
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(SearchResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<SearchResponseDto>> Search(
        [FromBody] SearchRequest request,
        CancellationToken cancellationToken)
    {
        var response = await _searchService.SearchAsync(request, cancellationToken);

        // No query text or chunk text in logs (work item 5.3).
        _logger.LogInformation(
            "Search ({Mode}): {ResultCount} result(s) in {TookMs} ms, top {Top}, filters: {Filters}",
            response.Mode,
            response.Results.Count,
            response.TookMs,
            request?.Top ?? _options.DefaultTop,
            HasFilters(request));

        return Ok(response);
    }

    /// <summary>Whether semantic search is available and the limits the UI should apply.</summary>
    [HttpGet("config")]
    [ProducesResponseType(typeof(SearchConfigurationDto), StatusCodes.Status200OK)]
    public ActionResult<SearchConfigurationDto> GetConfiguration()
    {
        var semantic = _queryEmbedder.IsEnabled;

        return Ok(new SearchConfigurationDto(
            semantic,
            semantic ? _queryEmbedder.ModelId : null,
            _options.KeywordLanguage,
            _options.DefaultTop,
            _options.MaxTop,
            _options.MaxQueryLength,
            _options.SnippetLength));
    }

    private static string HasFilters(SearchRequest? request)
    {
        if (request is null)
        {
            return "none";
        }

        var parts = new List<string>();
        if (request.DocTypes?.Count > 0)
        {
            parts.Add($"types={request.DocTypes.Count}");
        }

        if (request.Tags?.Count > 0)
        {
            parts.Add($"tags={request.Tags.Count}");
        }

        if (request.DocumentDateFrom is not null || request.DocumentDateTo is not null)
        {
            parts.Add("date");
        }

        return parts.Count == 0 ? "none" : string.Join(", ", parts);
    }
}

/// <summary>
/// <see cref="SemanticSearchEnabled"/> mirrors <c>Embedding:Enabled</c>; when true the
/// provider can still be down, which only shows as a keyword-only notice in a search response.
/// </summary>
public sealed record SearchConfigurationDto(
    bool SemanticSearchEnabled,
    string? EmbeddingModel,
    string KeywordLanguage,
    int DefaultTop,
    int MaxTop,
    int MaxQueryLength,
    int SnippetLength);
