namespace PrivateRag.Application.Chat;

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PrivateRag.Application.Search;

/// <summary>A numbered search result offered to the model as <c>[n]</c>.</summary>
public sealed record PromptSource(int Number, SearchResultItemDto Result);

/// <summary>Builds the answer prompt (ADR-0010, D1/D3) and keeps the context within budget.</summary>
public static partial class PromptBuilder
{
    /// <summary>The fixed reply that means "the documents do not answer this".</summary>
    public const string NotFoundAnswer = "I could not find an answer to this question in your documents.";

    public static readonly string SystemPrompt =
        "You answer questions about the user's own documents (leases, policies, contracts). Rules:\n" +
        "1. Use only the numbered sources in the user message. Do not use outside knowledge.\n" +
        "2. Support every statement with source markers such as [1] or [2][3].\n" +
        "3. If the sources do not answer the question, reply exactly: " + NotFoundAnswer + "\n" +
        "4. Be concise: at most 150 words. Copy amounts, dates, names and clause numbers exactly.\n" +
        "5. Never invent source numbers that are not listed.\n" +
        "6. Earlier answers in this conversation are context only: base every statement on the current numbered sources and cite them.";

    [GeneratedRegex(@"\[\s*(\d{1,3})\s*\]")]
    private static partial Regex MarkerPattern();

    /// <summary>
    /// Numbers the results 1..n, skipping empty texts, and stops adding sources when the next
    /// one would exceed <paramref name="maxCharacters"/>. The first result is always kept.
    /// </summary>
    public static IReadOnlyList<PromptSource> SelectContext(IReadOnlyList<SearchResultItemDto> results, int maxCharacters)
    {
        ArgumentNullException.ThrowIfNull(results);

        var sources = new List<PromptSource>();
        var used = 0;
        foreach (var result in results)
        {
            var text = result.Text?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                continue;
            }

            if (sources.Count > 0 && used + text.Length > maxCharacters)
            {
                break;
            }

            sources.Add(new PromptSource(sources.Count + 1, result));
            used += text.Length;
        }

        return sources;
    }

    /// <summary>
    /// The conversation so far as model messages (ADR-0011, D3): the last
    /// <paramref name="maxMessages"/>, dropping the oldest until the total fits
    /// <paramref name="maxCharacters"/>; [n] markers are stripped from assistant answers.
    /// </summary>
    public static IReadOnlyList<ChatMessage> HistoryMessages(
        IReadOnlyList<ChatMessage> history,
        int maxMessages,
        int maxCharacters)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (maxMessages <= 0 || history.Count == 0)
        {
            return [];
        }

        var recent = history
            .Skip(Math.Max(0, history.Count - maxMessages))
            .Select(m => new ChatMessage(m.Role, m.Role == ChatRoles.Assistant ? QueryRewriter.StripMarkers(m.Content) : m.Content))
            .ToList();

        var total = recent.Sum(m => m.Content.Length);
        while (recent.Count > 1 && total > maxCharacters)
        {
            total -= recent[0].Content.Length;
            recent.RemoveAt(0);
        }

        return recent;
    }

    public static string BuildUserMessage(string question, IReadOnlyList<PromptSource> sources)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        ArgumentNullException.ThrowIfNull(sources);

        var builder = new StringBuilder("Sources:\n\n");
        foreach (var source in sources)
        {
            var result = source.Result;
            builder.Append('[').Append(source.Number.ToString(CultureInfo.InvariantCulture)).Append("] ")
                .Append(result.DocumentName).Append(" (").Append(result.DocType).Append(", p. ").Append(result.PageStart);
            if (result.PageEnd != result.PageStart)
            {
                builder.Append('–').Append(result.PageEnd);
            }

            if (!string.IsNullOrWhiteSpace(result.SectionPath))
            {
                builder.Append(", ").Append(result.SectionPath);
            }

            builder.Append(")\n").Append(result.ResultText()).Append("\n\n");
        }

        builder.Append("Question: ").Append(question.Trim()).Append("\n\nAnswer with citations:");
        return builder.ToString();
    }

    /// <summary>
    /// Keeps only markers that point to a real source, removes the others and renumbers the
    /// kept ones 1..k in order of first appearance, so the model cannot invent citations.
    /// </summary>
    public static (string Answer, IReadOnlyList<AnswerSourceDto> Sources, bool Found) ProcessAnswer(
        string? answer,
        IReadOnlyList<PromptSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);

        var text = (answer ?? string.Empty).Trim();
        // The system prompt asks for exactly the not-found sentence. A reply that contains it (the model often adds a remark
        // and citations, e.g. "I could not find an answer ... The lease bans pets [1].") is a refusal: it does not answer the question.
        if (text.Length == 0 || Normalize(text).Contains(Normalize(NotFoundAnswer), StringComparison.Ordinal))
        {
            return (NotFoundAnswer, [], false);
        }

        var order = new List<int>();
        var renamed = MarkerPattern().Replace(text, match =>
        {
            var number = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            if (number < 1 || number > sources.Count)
            {
                return string.Empty;
            }

            if (!order.Contains(number))
            {
                order.Add(number);
            }

            return "[" + (order.IndexOf(number) + 1).ToString(CultureInfo.InvariantCulture) + "]";
        });

        renamed = Regex.Replace(renamed, @" {2,}", " ");

        var cited = order
            .Select((number, index) => ToDto(index + 1, sources[number - 1].Result))
            .ToList();

        return (renamed, cited, true);
    }

    private static AnswerSourceDto ToDto(int number, SearchResultItemDto result) =>
        new(number, result.ChunkId, result.DocumentId, result.DocumentName, result.DocType,
            result.PageStart, result.PageEnd, result.SectionPath, result.Snippet, result.Text);

    private static string Normalize(string text) =>
        Regex.Replace(text, @"[\s*""']", string.Empty).TrimEnd('.');
}

internal static class SearchResultTextExtensions
{
    /// <summary>Chunk text without the Markdown heading hashes, to keep the prompt compact.</summary>
    public static string ResultText(this SearchResultItemDto result) =>
        Regex.Replace(result.Text.Trim(), @"(?m)^#+\s*", string.Empty);
}
