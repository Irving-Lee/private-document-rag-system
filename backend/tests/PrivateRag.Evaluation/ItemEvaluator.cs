namespace PrivateRag.Evaluation;

using System.Globalization;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Evaluation;
using PrivateRag.Application.Search;

/// <summary>Outcome of one golden item. <c>null</c> = not applicable or not decided.</summary>
public sealed record ItemResult(
    string Id,
    string Type,
    string Category,
    string Query,
    bool? Found,
    int? Rank,
    bool? Facts,
    bool? Faithful,
    bool? Correct,
    string? JudgeReason,
    bool? RewriteOk,
    bool? Refused,
    bool? HistoryFound,
    bool? HistoryFacts,
    long? SearchMs,
    long? AnswerMs,
    IReadOnlyList<string> CitedDocuments,
    string? Answer,
    string? Error)
{
    /// <summary>True when retrieval was measured for this item (answerable and follow-up items), also in retrieval-only mode.</summary>
    public bool RetrievalChecked { get; init; }

    /// <summary>RRF score of the best search result (evidence-threshold analysis, ADR-0012); <c>null</c> when no search was recorded.</summary>
    public double? TopScore { get; init; }

    /// <summary>Cosine similarity of the best result (1 - distance), rounded to 4 places; null without a vector hit (ADR-0016 calibration).</summary>
    public double? TopSimilarity { get; init; }

    /// <summary>Answer confidence returned by the service (ADR-0016): high, medium, low or none.</summary>
    public string? Confidence { get; init; }
}

/// <summary>Runs one golden item through the real services (ADR-0012, D3).</summary>
public sealed class ItemEvaluator
{
    public const int TopK = 8;

    private readonly ISearchService _search;
    private readonly IAnswerService _answers;
    private readonly IConversationAnswerService _conversations;
    private readonly IConversationStore _store;
    private readonly AnswerJudge? _judge;
    private readonly bool _retrievalOnly;
    private readonly bool _judgeAnswers;

    public ItemEvaluator(
        ISearchService search,
        IAnswerService answers,
        IConversationAnswerService conversations,
        IConversationStore store,
        AnswerJudge? judge,
        bool retrievalOnly,
        bool judgeAnswers)
    {
        _search = search;
        _answers = answers;
        _conversations = conversations;
        _store = store;
        _judge = judge;
        _retrievalOnly = retrievalOnly;
        _judgeAnswers = judgeAnswers;
    }

    public async Task<ItemResult> RunAsync(GoldenItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        try
        {
            return item.Type switch
            {
                GoldenItem.Answerable => await AnswerableAsync(item, cancellationToken),
                GoldenItem.Unanswerable => await UnanswerableAsync(item, cancellationToken),
                GoldenItem.FollowUp => await FollowUpAsync(item, cancellationToken),
                _ => throw new InvalidOperationException($"Unknown item type {item.Type}"),
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Empty(item, item.Question, error: exception.GetType().Name + ": " + exception.Message);
        }
    }

    private async Task<ItemResult> AnswerableAsync(GoldenItem item, CancellationToken cancellationToken)
    {
        var expected = item.Expected ?? throw new InvalidOperationException($"{item.Id} has no expected answer");
        var (search, rank) = await SearchAsync(item.Question, item, expected, cancellationToken);
        if (_retrievalOnly)
        {
            return Empty(item, item.Question, rank: rank, searchMs: search.TookMs) with { TopScore = BestScore(search.Results), TopSimilarity = BestSimilarity(search.Results) };
        }

        var answer = await _answers.AskAsync(Request(item, item.Question), cancellationToken);
        var judge = await JudgeAsync(item.Question, expected, answer.Found, answer.Answer, Sources(answer.Sources), cancellationToken);
        return new ItemResult(item.Id, item.Type, item.Category, item.Question, answer.Found, rank,
            FactsPresent(answer.Answer, expected.Answer), judge?.Faithful, judge?.Correct, judge?.Reason,
            null, null, null, null, search.TookMs, answer.TookMs,
            answer.Sources.Select(s => s.DocumentName).ToList(), answer.Answer, null) with { RetrievalChecked = true, Confidence = answer.Confidence };
    }

    private async Task<ItemResult> UnanswerableAsync(GoldenItem item, CancellationToken cancellationToken)
    {
        if (_retrievalOnly)
        {
            // No answer is produced, but the search runs anyway to record what the corpus "offers" for a question it cannot answer.
            var search = await _search.SearchAsync(SearchRequest(item, item.Question), cancellationToken);
            return Empty(item, item.Question, searchMs: search.TookMs) with { TopScore = BestScore(search.Results), TopSimilarity = BestSimilarity(search.Results) };
        }

        var answer = await _answers.AskAsync(Request(item, item.Question), cancellationToken);
        return new ItemResult(item.Id, item.Type, item.Category, item.Question, answer.Found, null, null, null, null, null,
            null, !answer.Found, null, null, null, answer.TookMs,
            answer.Sources.Select(s => s.DocumentName).ToList(), answer.Answer, null) with { Confidence = answer.Confidence };
    }

    private async Task<ItemResult> FollowUpAsync(GoldenItem item, CancellationToken cancellationToken)
    {
        var history = item.History ?? throw new InvalidOperationException($"{item.Id} has no history");
        var conversation = await _store.CreateAsync($"eval {item.Id}", cancellationToken);
        bool? historyFound = null;
        bool? historyFacts = null;

        if (_retrievalOnly)
        {
            var (finalSearch, finalRank) = await SearchAsync(item.Question, item, item.Expected!, cancellationToken);
            return Empty(item, item.Question, rank: finalRank, searchMs: finalSearch.TookMs) with { TopScore = BestScore(finalSearch.Results), TopSimilarity = BestSimilarity(finalSearch.Results) };
        }

        foreach (var turn in history)
        {
            var turnResult = await _conversations.AskAsync(conversation.Id, Request(item, turn.Question), cancellationToken);
            historyFound = turnResult.Answer.Found;
            historyFacts = FactsPresent(turnResult.Answer.Content, turn.Expected.Answer);
        }

        var result = await _conversations.AskAsync(conversation.Id, Request(item, item.Question), cancellationToken);
        var searchQuery = result.Question.SearchQuery ?? item.Question;
        var rewriteOk = item.ExpectedRewrite is { Count: > 0 } terms
            ? terms.All(term => GoldenSet.ContainsTerm(GoldenSet.Normalize(searchQuery), term))
            : (bool?)null;

        var (_, rank) = await SearchAsync(searchQuery, item, item.Expected!, cancellationToken);
        var sources = result.Answer.Sources.Select(s => (s.DocumentName, s.Text)).ToList();
        var judge = await JudgeAsync(item.Question, item.Expected!, result.Answer.Found, result.Answer.Content, sources, cancellationToken);

        return new ItemResult(item.Id, item.Type, item.Category, searchQuery, result.Answer.Found, rank,
            FactsPresent(result.Answer.Content, item.Expected!.Answer), judge?.Faithful, judge?.Correct, judge?.Reason,
            rewriteOk, null, historyFound, historyFacts, null, result.Answer.TookMs,
            sources.Select(s => s.DocumentName).ToList(), result.Answer.Content, null) with { RetrievalChecked = true, Confidence = result.Confidence };
    }

    private async Task<(SearchResponseDto Response, int? Rank)> SearchAsync(string query, GoldenItem item, ExpectedAnswer expected, CancellationToken cancellationToken)
    {
        var response = await _search.SearchAsync(SearchRequest(item, query), cancellationToken);
        return (response, RankOf(response.Results, expected));
    }

    public static double? BestScore(IReadOnlyList<SearchResultItemDto> results) =>
        results.Count == 0 ? null : results[0].Score;

    public static double? BestSimilarity(IReadOnlyList<SearchResultItemDto> results) =>
        results.Count == 0 || results[0].VectorDistance is not { } distance ? null : Math.Round(1 - distance, 4);

    public static int? RankOf(IReadOnlyList<SearchResultItemDto> results, ExpectedAnswer expected)
    {
        ArgumentNullException.ThrowIfNull(results);
        for (var i = 0; i < results.Count; i++)
        {
            if (GoldenSet.IsRelevant(expected, results[i].DocumentName, results[i].Text))
            {
                return i + 1;
            }
        }

        return null;
    }

    public static bool? FactsPresent(string answer, IReadOnlyList<string> terms)
    {
        if (terms.Count == 0)
        {
            return null;
        }

        var normalized = GoldenSet.Normalize(answer);
        return terms.All(term => GoldenSet.ContainsTerm(normalized, term));
    }

    private async Task<JudgeVerdict?> JudgeAsync(
        string question,
        ExpectedAnswer expected,
        bool found,
        string answer,
        IReadOnlyList<(string DocumentName, string Text)> sources,
        CancellationToken cancellationToken)
    {
        if (!_judgeAnswers || _judge is null || !found || sources.Count == 0)
        {
            return null;
        }

        return await _judge.JudgeAsync(question, expected.Evidence, answer, sources, cancellationToken);
    }

    private static IReadOnlyList<(string, string)> Sources(IReadOnlyList<AnswerSourceDto> sources) =>
        sources.Select(s => (s.DocumentName, s.Text)).ToList();

    private static AnswerRequest Request(GoldenItem item, string question) =>
        new(question, TopK,
            item.Filters?.DocTypes is { Count: > 0 } types ? types : null,
            Tags(item.Filters),
            item.Filters?.DocumentDateFrom is { } from ? DateOnly.Parse(from, CultureInfo.InvariantCulture) : null,
            item.Filters?.DocumentDateTo is { } to ? DateOnly.Parse(to, CultureInfo.InvariantCulture) : null);

    private static SearchRequest SearchRequest(GoldenItem item, string query) =>
        new(query, TopK,
            item.Filters?.DocTypes is { Count: > 0 } types ? types : null,
            Tags(item.Filters),
            item.Filters?.DocumentDateFrom is { } from ? DateOnly.Parse(from, CultureInfo.InvariantCulture) : null,
            item.Filters?.DocumentDateTo is { } to ? DateOnly.Parse(to, CultureInfo.InvariantCulture) : null);

    /// <summary>
    /// The item's own tag filter, unchanged. No <c>eval</c> tag is added: tag filters are "any of these tags", so adding it would
    /// match every corpus document. Isolation comes from the dedicated database, which holds nothing else.
    /// </summary>
    private static IReadOnlyList<string> Tags(GoldenFilters? filters) =>
        filters?.Tags is { Count: > 0 } tags ? tags : [];

    private static ItemResult Empty(GoldenItem item, string query, int? rank = null, long? searchMs = null, string? error = null) =>
        new ItemResult(item.Id, item.Type, item.Category, query, null, rank, null, null, null, null, null, null, null, null,
            searchMs, null, [], null, error)
        {
            // Line 81 (error) and line 106 (no relevant chunk in retrieval-only mode) are not retrieval measurements.
            RetrievalChecked = rank is not null,
        };
}
