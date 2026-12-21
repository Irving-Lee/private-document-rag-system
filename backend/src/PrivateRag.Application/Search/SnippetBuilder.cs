namespace PrivateRag.Application.Search;

using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Plain-text result snippets (ADR-0009, D4): whitespace collapsed, at most
/// <c>maxLength</c> characters, starting near the first occurrence of a query term
/// (cut at word boundaries) and marked with "…" when cut. Highlighting is the UI's job.
/// </summary>
public static partial class SnippetBuilder
{
    private static readonly string[] Operators = ["or", "and", "not"];

    /// <summary>Letters/digits with inner punctuation, so "1,450" or "12.3" stay whole.</summary>
    [GeneratedRegex(@"[\p{L}\p{N}]+(?:[.,'’\-][\p{L}\p{N}]+)*")]
    private static partial Regex TermPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespacePattern();

    /// <summary>Searchable words of a websearch-style query: quotes and operators removed, 2+ characters.</summary>
    public static IReadOnlyList<string> ExtractTerms(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        return TermPattern()
            .Matches(query)
            .Select(match => match.Value)
            .Where(term => term.Length >= 2 && !Operators.Contains(term, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string Build(string text, string? query, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);

        var normalized = WhitespacePattern().Replace(text, " ").Trim();
        if (normalized.Length <= maxLength)
        {
            return normalized;
        }

        var hit = FindFirstTerm(normalized, ExtractTerms(query));
        var start = hit < 0 ? 0 : Math.Max(0, hit - maxLength / 5);
        if (start > 0)
        {
            var space = normalized.IndexOf(' ', start);
            if (space >= 0 && space < hit + 1)
            {
                start = space + 1;
            }
        }

        var end = Math.Min(normalized.Length, start + maxLength);
        if (end < normalized.Length)
        {
            var lastSpace = normalized.LastIndexOf(' ', end - 1, end - start);
            if (lastSpace > start)
            {
                end = lastSpace;
            }
        }

        var builder = new StringBuilder(normalized.Length);
        if (start > 0)
        {
            builder.Append('…');
        }

        builder.Append(normalized, start, end - start);
        if (end < normalized.Length)
        {
            builder.Append('…');
        }

        return builder.ToString();
    }

    /// <summary>Earliest whole-word, case-insensitive occurrence of any term; -1 when none.</summary>
    private static int FindFirstTerm(string text, IReadOnlyList<string> terms)
    {
        var best = -1;
        foreach (var term in terms)
        {
            var index = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
            while (index >= 0)
            {
                var beforeOk = index == 0 || !IsWordChar(text[index - 1]);
                var after = index + term.Length;
                var afterOk = after >= text.Length || !IsWordChar(text[after]);
                if (beforeOk && afterOk)
                {
                    break;
                }

                index = index + 1 < text.Length
                    ? text.IndexOf(term, index + 1, StringComparison.OrdinalIgnoreCase)
                    : -1;
            }

            if (index >= 0 && (best < 0 || index < best))
            {
                best = index;
            }
        }

        return best;
    }

    private static bool IsWordChar(char value) => char.IsLetterOrDigit(value);
}
