namespace PrivateRag.Application.Chat;

using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

/// <summary>The search query of a turn and how it was chosen (ADR-0011, D2).</summary>
/// <param name="Query">Query sent to search.</param>
/// <param name="Rewritten">The model produced a valid standalone question.</param>
/// <param name="Fallback">The rewrite failed; <paramref name="Query"/> joins the previous query and the follow-up.</param>
public sealed record RewriteResult(string Query, bool Rewritten, bool Fallback)
{
    public static RewriteResult AsIs(string question) => new(question, false, false);
}

/// <summary>Turns a follow-up ("and when is it due?") into a standalone search question.</summary>
public interface IQueryRewriter
{
    /// <param name="history">Earlier messages (oldest first), citation markers already stripped.</param>
    /// <param name="previousSearchQuery">The query search used for the previous turn, if any.</param>
    /// <param name="followUp">The new question.</param>
    Task<RewriteResult> RewriteAsync(
        IReadOnlyList<ChatMessage> history,
        string? previousSearchQuery,
        string followUp,
        CancellationToken cancellationToken = default);
}

/// <summary>Cleaning, validation and the fallback query (ADR-0011, D2). Pure functions, unit-tested.</summary>
public static partial class QueryRewriter
{
    public const int MaxQueryLength = 200;
    public const int MaxWords = 30;
    public const int FallbackPreviousCap = 100;
    public const int SearchMaxQueryLength = 500;

    public static readonly string RewriteSystemPrompt =
        "You rewrite a follow-up message into one complete, standalone search question for a private document search. Rules:\n" +
        "1. Use the earlier conversation to resolve references such as \"it\", \"that\", \"then\", \"what about\".\n" +
        "2. Keep names, numbers, dates, amounts and clause numbers exactly as written.\n" +
        "3. Do not answer the question.\n" +
        "4. Output only the question, at most 30 words, on one line.\n" +
        "5. If the message is already standalone, repeat it unchanged.";

    [GeneratedRegex(@"\[\s*\d{1,3}\s*\]")]
    private static partial Regex CitationPattern();

    [GeneratedRegex(@"\d+(?:[.,:]\d+)*")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"[^\p{L}\p{N}]")]
    private static partial Regex NotLetterOrDigit();

    /// <summary>
    /// Takes the text after the last "Standalone question:" label, the first non-empty line,
    /// and removes list markers, quotes and a "Question:" prefix.
    /// </summary>
    public static string Clean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var text = raw.Replace("\r\n", "\n");
        var label = text.LastIndexOf("standalone question", StringComparison.OrdinalIgnoreCase);
        if (label >= 0)
        {
            var after = text[(label + "standalone question".Length)..];
            text = after.StartsWith(':') ? after[1..] : after;
        }

        var line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? string.Empty;

        // "- **Question: ...**" -> "..."
        line = line.TrimStart('-', '>', '*', '#', ' ', '\t');
        if (line.StartsWith("question", StringComparison.OrdinalIgnoreCase))
        {
            var colon = line.IndexOf(':');
            if (colon is > 0 and < 10)
            {
                line = line[(colon + 1)..];
            }
        }

        return line.Trim(' ', '\t', '"', '\'', '“', '”', '‘', '’', '*');
    }

    /// <summary>Why <paramref name="candidate"/> is not an acceptable standalone question, or null.</summary>
    public static string? Reject(string candidate, string followUp)
    {
        if (candidate.Length == 0)
        {
            return "empty";
        }

        if (candidate.Length > MaxQueryLength)
        {
            return "too long";
        }

        if (candidate.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > MaxWords)
        {
            return "too many words";
        }

        if (CitationPattern().IsMatch(candidate) || candidate.Contains("Sources:", StringComparison.OrdinalIgnoreCase))
        {
            return "looks like an answer with citations";
        }

        if (Normalize(candidate).Contains(Normalize(PromptBuilder.NotFoundAnswer), StringComparison.Ordinal))
        {
            return "not-found answer";
        }

        if (string.Equals(Normalize(candidate), Normalize(followUp), StringComparison.Ordinal))
        {
            return "unchanged follow-up";
        }

        foreach (Match number in NumberPattern().Matches(followUp))
        {
            if (!candidate.Contains(number.Value, StringComparison.Ordinal))
            {
                return $"dropped '{number.Value}'";
            }
        }

        return null;
    }

    /// <summary>
    /// The query used when the rewrite fails: the follow-up plus the previous query search used
    /// (rewritten if it was), capped so the whole query stays within the search limit.
    /// </summary>
    public static string BuildFallback(string? previousSearchQuery, string followUp)
    {
        var follow = followUp.Trim();
        var previous = SingleLine(previousSearchQuery ?? string.Empty);
        if (previous.Length == 0 || Normalize(follow).StartsWith(Normalize(previous), StringComparison.Ordinal))
        {
            return Cap(follow, SearchMaxQueryLength);
        }

        previous = CapAtWord(previous, FallbackPreviousCap);
        var room = SearchMaxQueryLength - follow.Length - 1;
        if (room < 20)
        {
            // The follow-up alone already fills the query.
            return Cap(follow, SearchMaxQueryLength);
        }

        return $"{follow} {CapAtWord(previous, room)}";
    }

    /// <summary>Removes [n] markers so earlier answers cannot leak stale citation numbers.</summary>
    public static string StripMarkers(string text)
    {
        var stripped = CitationPattern().Replace(text, string.Empty);
        stripped = Regex.Replace(stripped, @"\s+([.,;:!?)])", "$1");
        return Regex.Replace(stripped, @" {2,}", " ").Trim();
    }

    private static string SingleLine(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Normalize(string text) =>
        NotLetterOrDigit().Replace(text.ToLowerInvariant(), string.Empty);

    private static string Cap(string text, int max) => text.Length <= max ? text : text[..max].TrimEnd();

    private static string CapAtWord(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        var cut = text[..max];
        var lastSpace = cut.LastIndexOf(' ');
        return (lastSpace > max / 2 ? cut[..lastSpace] : cut).TrimEnd();
    }
}

/// <summary>
/// LLM rewriter (ADR-0011, D2): temperature 0, own timeout, strict validation; any failure
/// (bad output, timeout, model down) becomes the fallback query. Only a cancelled request
/// (the user pressed Stop or disconnected) is propagated.
/// </summary>
public sealed class LlmQueryRewriter : IQueryRewriter
{
    private readonly IChatModel _model;
    private readonly ChatOptions _options;
    private readonly ILogger<LlmQueryRewriter> _logger;
    private readonly TimeProvider _time;

    public LlmQueryRewriter(IChatModel model, ChatOptions options, ILogger<LlmQueryRewriter> logger, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(time);
        _model = model;
        _options = options;
        _logger = logger;
        _time = time;
    }

    public async Task<RewriteResult> RewriteAsync(
        IReadOnlyList<ChatMessage> history,
        string? previousSearchQuery,
        string followUp,
        CancellationToken cancellationToken = default)
    {
        if (!_options.RewriteFollowUps || history.Count == 0)
        {
            return RewriteResult.AsIs(followUp);
        }

        var fallback = QueryRewriter.BuildFallback(previousSearchQuery, followUp);
        string raw;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(_options.RewriteTimeoutSeconds), _time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

            var recent = history.Skip(Math.Max(0, history.Count - _options.RewriteHistoryMessages)).ToList();
            var conversation = string.Join("\n", recent.Select(m => $"{m.Role}: {m.Content}"));
            var messages = new List<ChatMessage>
            {
                ChatMessage.System(QueryRewriter.RewriteSystemPrompt),
                ChatMessage.User($"Earlier conversation:\n{conversation}\n\nLast message: {followUp.Trim()}\n\nStandalone question:"),
            };

            raw = await _model.CompleteAsync(messages, linked.Token, temperature: 0);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Timeouts, an unreachable model and unexpected errors never fail the turn.
            _logger.LogWarning("Query rewrite failed ({Reason}); using the fallback query.", exception is OperationCanceledException ? "timeout" : exception.GetType().Name);
            return new RewriteResult(fallback, false, true);
        }

        var cleaned = QueryRewriter.Clean(raw);
        var reason = QueryRewriter.Reject(cleaned, followUp);
        if (reason is not null)
        {
            // No text: the reason describes the model output, never the question.
            _logger.LogInformation("Query rewrite rejected ({Reason}); using the fallback query.", reason);
            return new RewriteResult(fallback, false, true);
        }

        return new RewriteResult(cleaned, true, false);
    }
}
