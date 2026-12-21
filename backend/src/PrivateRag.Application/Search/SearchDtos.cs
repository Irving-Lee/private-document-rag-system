namespace PrivateRag.Application.Search;

/// <summary>
/// A search as sent by the client. Unknown document types, too many tags and inverted date
/// ranges are rejected; an empty list means "no filter" (ADR-0009, D3).
/// </summary>
public sealed record SearchRequest(
    string? Query,
    int? Top = null,
    IReadOnlyList<string>? DocTypes = null,
    IReadOnlyList<string>? Tags = null,
    DateOnly? DocumentDateFrom = null,
    DateOnly? DocumentDateTo = null);

/// <summary>Normalized filters. <see cref="DocTypes"/> holds canonical enum names (e.g. <c>Lease</c>).</summary>
public sealed record SearchFilters(
    IReadOnlyList<string> DocTypes,
    IReadOnlyList<string> Tags,
    DateOnly? DocumentDateFrom,
    DateOnly? DocumentDateTo)
{
    public static readonly SearchFilters None = new([], [], null, null);

    public bool IsEmpty => DocTypes.Count == 0 && Tags.Count == 0 && DocumentDateFrom is null && DocumentDateTo is null;
}

/// <summary>A request that passed validation.</summary>
public sealed record ValidatedSearch(string Query, int Top, SearchFilters Filters);

/// <summary>Which ranked list(s) a result came from.</summary>
public static class SearchMatchModes
{
    public const string Vector = "vector";
    public const string Keyword = "keyword";
    public const string Both = "both";
}

/// <summary>Whole-response mode: <c>hybrid</c> when the query was embedded, otherwise <c>keyword</c>.</summary>
public static class SearchModes
{
    public const string Hybrid = "hybrid";
    public const string Keyword = "keyword";
}

public sealed record SearchResultItemDto(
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
    string Text,
    string Snippet,
    string MatchMode,
    double Score,
    int? VectorRank,
    int? KeywordRank,
    double? VectorDistance,
    double? KeywordScore);

/// <summary>
/// <paramref name="Notice"/> explains a keyword-only fallback; null in hybrid mode.
/// <see cref="TookMs"/> measures the server-side search.
/// </summary>
public sealed record SearchResponseDto(
    string Mode,
    string? Notice,
    long TookMs,
    IReadOnlyList<SearchResultItemDto> Results);
