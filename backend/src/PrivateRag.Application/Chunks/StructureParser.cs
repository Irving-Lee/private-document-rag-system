namespace PrivateRag.Application.Chunks;

using System.Text;
using System.Text.RegularExpressions;

public enum TextBlockKind
{
    Heading,
    Paragraph,
    ListItem,
    Table,
}

/// <summary>
/// A structural block of document text. <see cref="Start"/> and <see cref="End"/> are a
/// half-open UTF-16 range into the source text; whitespace between blocks is not part of any block.
/// </summary>
public sealed record TextBlock(TextBlockKind Kind, int Level, int Start, int End, string SectionPath);

/// <summary>
/// Splits document text into headings, paragraphs, list runs and tables and assigns each
/// block a section path derived from the headings seen so far (for example
/// <c>Lease Agreement › Clause 12 › Subletting</c>).
/// </summary>
public static partial class StructureParser
{
    private const int MaxHeadingLength = 100;
    private const int MaxCapsHeadingLength = 60;
    private const int MaxHeadingTitleLength = 80;
    private const int MaxClauseTitleLength = 60;

    public static IReadOnlyList<TextBlock> Parse(string text) => Parse(text, ChunkingOptions.MaxSectionPathLength);

    public static IReadOnlyList<TextBlock> Parse(string text, int maxSectionPathLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSectionPathLength, 16);

        var blocks = new List<TextBlock>();
        var stack = new List<(int Level, string Title)>();
        var length = text.Length;
        var position = 0;

        var paragraphStart = -1;
        var paragraphEnd = -1;
        var listStart = -1;
        var listEnd = -1;
        var tableStart = -1;
        var tableEnd = -1;

        void FlushParagraph()
        {
            if (paragraphStart >= 0)
            {
                blocks.Add(new TextBlock(TextBlockKind.Paragraph, 0, paragraphStart, paragraphEnd, BuildPath(stack, maxSectionPathLength)));
                paragraphStart = paragraphEnd = -1;
            }
        }

        void FlushList()
        {
            if (listStart >= 0)
            {
                blocks.Add(new TextBlock(TextBlockKind.ListItem, 0, listStart, listEnd, BuildPath(stack, maxSectionPathLength)));
                listStart = listEnd = -1;
            }
        }

        void FlushTable()
        {
            if (tableStart >= 0)
            {
                blocks.Add(new TextBlock(TextBlockKind.Table, 0, tableStart, tableEnd, BuildPath(stack, maxSectionPathLength)));
                tableStart = tableEnd = -1;
            }
        }

        while (position < length)
        {
            var lineEnd = text.IndexOf('\n', position);
            if (lineEnd < 0)
            {
                lineEnd = length;
            }

            var next = lineEnd < length ? lineEnd + 1 : length;
            var contentEnd = lineEnd;
            if (contentEnd > position && text[contentEnd - 1] == '\r')
            {
                contentEnd--;
            }

            var line = text.AsSpan(position, contentEnd - position);
            var trimmed = line.Trim();
            if (trimmed.IsEmpty)
            {
                FlushParagraph();
                FlushList();
                FlushTable();
                position = next;
                continue;
            }

            var leading = line.Length - line.TrimStart().Length;
            var trimmedStart = position + leading;
            var trimmedEnd = trimmedStart + trimmed.Length;

            if (trimmed[0] == '|')
            {
                FlushParagraph();
                FlushList();
                if (tableStart < 0)
                {
                    tableStart = trimmedStart;
                }

                tableEnd = trimmedEnd;
                position = next;
                continue;
            }

            FlushTable();

            if (IsListItem(trimmed))
            {
                FlushParagraph();
                if (listStart < 0)
                {
                    listStart = trimmedStart;
                }

                listEnd = trimmedEnd;
                position = next;
                continue;
            }

            FlushList();

            if (TryHeading(text, next, lineEnd, trimmed, trimmedStart, trimmedEnd, out var heading))
            {
                FlushParagraph();
                PushHeading(stack, heading.Level, heading.Title);
                blocks.Add(new TextBlock(TextBlockKind.Heading, heading.Level, heading.Start, heading.End, BuildPath(stack, maxSectionPathLength)));
                position = heading.NextPosition;
                continue;
            }

            if (paragraphStart < 0)
            {
                paragraphStart = trimmedStart;
            }

            paragraphEnd = trimmedEnd;
            position = next;
        }

        FlushParagraph();
        FlushList();
        FlushTable();
        return blocks;
    }

    private readonly record struct Heading(int Level, int Start, int End, string Title, int NextPosition);

    private static bool TryHeading(string text, int nextLineStart, int lineEnd, ReadOnlySpan<char> trimmed, int trimmedStart, int trimmedEnd, out Heading heading)
    {
        heading = default;

        // Markdown ATX heading: # Title, ## Title ...
        var hashes = 0;
        while (hashes < trimmed.Length && trimmed[hashes] == '#')
        {
            hashes++;
        }

        if (hashes is >= 1 and <= 6 && hashes < trimmed.Length && char.IsWhiteSpace(trimmed[hashes]))
        {
            var title = trimmed[hashes..].Trim().TrimEnd('#').Trim().ToString();
            if (title.Length > 0)
            {
                heading = new Heading(hashes, trimmedStart, trimmedEnd, title, nextLineStart);
                return true;
            }
        }

        // Underlined heading: a line followed by === or ---
        if (nextLineStart < text.Length && trimmed.Length <= MaxHeadingLength)
        {
            var underlineEnd = text.IndexOf('\n', nextLineStart);
            if (underlineEnd < 0)
            {
                underlineEnd = text.Length;
            }

            var underlineContentEnd = underlineEnd > nextLineStart && text[underlineEnd - 1] == '\r' ? underlineEnd - 1 : underlineEnd;
            var underline = text.AsSpan(nextLineStart, underlineContentEnd - nextLineStart).Trim();

            if (underline.Length >= 2 && (IsAll(underline, '=') || IsAll(underline, '-')))
            {
                var level = underline[0] == '=' ? 1 : 2;
                var after = underlineEnd < text.Length ? underlineEnd + 1 : text.Length;
                heading = new Heading(level, trimmedStart, underlineContentEnd - (text.AsSpan(nextLineStart, underlineContentEnd - nextLineStart).Length - text.AsSpan(nextLineStart, underlineContentEnd - nextLineStart).TrimEnd().Length), TrimTitle(trimmed.ToString()), after);
                return true;
            }
        }

        // Keyword headings: Section 7, Article IV, Clause 12.3 – Renewal
        var match = KeywordHeadingRegex().Match(trimmed.ToString());
        if (match.Success)
        {
            var number = match.Groups["number"].Value;
            var title = new StringBuilder(match.Groups["keyword"].Value).Append(' ').Append(number);
            var rest = match.Groups["rest"].Value.Trim();
            if (rest.Length > 0)
            {
                title.Append(' ').Append(TrimTitle(rest));
            }

            var level = number.Count(c => c == '.') + 1;
            heading = new Heading(level, trimmedStart, trimmedEnd, title.ToString(), nextLineStart);
            return true;
        }

        // Numbered clauses: 12.3 Subletting, 12.3. The tenant shall not sublet.
        match = ClauseHeadingRegex().Match(trimmed.ToString());
        if (match.Success)
        {
            var number = match.Groups["number"].Value;
            var rest = match.Groups["rest"].Value.Trim();

            // "12.3" is a clause; a bare "3 Something." at line start is usually just a sentence.
            var looksLikeClause = number.Contains('.')
                || (rest.Length is > 0 and <= MaxHeadingTitleLength && !rest.EndsWith('.') && !rest.EndsWith(',') && char.IsUpper(rest[0]));

            if (looksLikeClause && !IsYearLike(number))
            {
                var title = rest.Length == 0 ? number : number + " " + FirstClauseTitle(rest);
                var level = number.Count(c => c == '.') + 1;
                heading = new Heading(level, trimmedStart, trimmedEnd, title, nextLineStart);
                return true;
            }
        }

        // ALL-CAPS heading lines
        if (IsCapsHeading(trimmed))
        {
            heading = new Heading(1, trimmedStart, trimmedEnd, TrimTitle(trimmed.TrimEnd(['.', ':']).ToString()), nextLineStart);
            return true;
        }

        return false;
    }

    private static bool IsListItem(ReadOnlySpan<char> line)
    {
        var trimmed = line.TrimStart();
        if (trimmed.IsEmpty)
        {
            return false;
        }

        // - item, * item, • item
        if (trimmed[0] is '-' or '*' or '•' or '◦')
        {
            return trimmed.Length > 1 && char.IsWhiteSpace(trimmed[1]);
        }

        // (a) item, (iv) item, (1) item
        if (trimmed[0] == '(')
        {
            var close = trimmed.IndexOf(')');
            if (close is > 1 and <= 5 && close + 1 < trimmed.Length && char.IsWhiteSpace(trimmed[close + 1]))
            {
                return IsAlphaNumericMarker(trimmed[1..close]);
            }
        }

        // a) item, iv. item, 1. item. A single-letter marker followed by '.' (A. Smith) is an
        // initial, not a list item; a single digit (1. Pay rent) is.
        var markerEnd = 0;
        while (markerEnd < trimmed.Length && (char.IsLetterOrDigit(trimmed[markerEnd])))
        {
            markerEnd++;
        }

        if (markerEnd is > 0 and <= 4 && markerEnd < trimmed.Length - 1
            && (trimmed[markerEnd] == ')' || (trimmed[markerEnd] == '.' && (markerEnd > 1 || char.IsDigit(trimmed[0]))))
            && char.IsWhiteSpace(trimmed[markerEnd + 1]))
        {
            return IsAlphaNumericMarker(trimmed[..markerEnd]);
        }

        return false;
    }

    private static bool IsAlphaNumericMarker(ReadOnlySpan<char> marker)
    {
        foreach (var c in marker)
        {
            if (!char.IsLetterOrDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsCapsHeading(ReadOnlySpan<char> line)
    {
        if (line.Length > MaxCapsHeadingLength)
        {
            return false;
        }

        var last = line[^1];
        if (last is ',' or ';' or '.')
        {
            return false;
        }

        var letters = 0;
        foreach (var c in line)
        {
            if (char.IsLower(c))
            {
                return false;
            }

            if (char.IsLetter(c))
            {
                letters++;
            }
        }

        return letters >= 3;
    }

    private static bool IsYearLike(string number) => !number.Contains('.') && number.Length == 4;

    private static bool IsAll(ReadOnlySpan<char> span, char value)
    {
        foreach (var c in span)
        {
            if (c != value)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>First sentence (or first 60 characters) of clause text, used as the heading title.</summary>
    private static string FirstClauseTitle(string rest)
    {
        var text = rest.Trim();
        var end = text.Length;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is '.' or ':' or ';' or '?' or '!')
            {
                end = i;
                break;
            }
        }

        var title = text[..end].Trim();
        if (title.Length <= MaxClauseTitleLength)
        {
            return title;
        }

        return CutAtWord(title, MaxClauseTitleLength) + "…";
    }

    private static string TrimTitle(string title)
    {
        var collapsed = WhitespaceRegex().Replace(title, " ").Trim();
        if (collapsed.Length <= MaxHeadingTitleLength)
        {
            return collapsed;
        }

        return CutAtWord(collapsed, MaxHeadingTitleLength) + "…";
    }

    private static string CutAtWord(string text, int max)
    {
        var cut = text.LastIndexOf(' ', max);
        if (cut < max / 2)
        {
            cut = max;
        }

        if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return text[..cut].TrimEnd();
    }

    private static void PushHeading(List<(int Level, string Title)> stack, int level, string title)
    {
        while (stack.Count > 0 && stack[^1].Level >= level)
        {
            stack.RemoveAt(stack.Count - 1);
        }

        stack.Add((level, title));
    }

    private static string BuildPath(List<(int Level, string Title)> stack, int maxLength)
    {
        if (stack.Count == 0)
        {
            return string.Empty;
        }

        string Join(int from)
        {
            var builder = new StringBuilder();
            for (var i = from; i < stack.Count; i++)
            {
                if (builder.Length > 0)
                {
                    builder.Append(" › ");
                }

                builder.Append(stack[i].Title);
            }

            return builder.ToString();
        }

        var start = 0;
        var path = Join(0);

        // Drop outer levels first so the most specific section survives the length limit.
        while (start < stack.Count - 1 && path.Length > maxLength)
        {
            start++;
            path = Join(start);
        }

        if (path.Length <= maxLength)
        {
            return path;
        }

        var cut = maxLength;
        if (char.IsHighSurrogate(path[cut - 1]))
        {
            cut--;
        }

        return path[..cut].TrimEnd();
    }

    [GeneratedRegex(@"^(?<keyword>Section|Article|Clause|Part|Chapter|Schedule|Annex|Exhibit|Appendix)\s+(?<number>[0-9IVXLCDM]+(?:\.[0-9]+)*)[.:\-\u2013\u2014)]?\s*(?<rest>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex KeywordHeadingRegex();

    [GeneratedRegex(@"^(?<number>\d{1,3}(?:\.\d{1,3}){0,3})\.?(?:[ \t]+(?<rest>\S.*))?$")]
    private static partial Regex ClauseHeadingRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
