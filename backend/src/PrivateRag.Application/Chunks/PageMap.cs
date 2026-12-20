namespace PrivateRag.Application.Chunks;

/// <summary>
/// Joins per-page text into one document text and maps offsets in that text
/// back to 1-based page numbers, so every chunk can record a page range.
/// </summary>
public sealed class PageMap
{
    public const string PageSeparator = "\n\n";

    private readonly int[] _pageStarts;
    private readonly int[] _pageEnds;

    private PageMap(string text, int[] pageStarts, int[] pageEnds)
    {
        Text = text;
        _pageStarts = pageStarts;
        _pageEnds = pageEnds;
    }

    public string Text { get; }

    public int PageCount => _pageStarts.Length;

    public static PageMap Create(IReadOnlyList<string> pageTexts)
    {
        ArgumentNullException.ThrowIfNull(pageTexts);

        if (pageTexts.Count == 0)
        {
            return new PageMap(string.Empty, [], []);
        }

        var builder = new System.Text.StringBuilder();
        var starts = new int[pageTexts.Count];
        var ends = new int[pageTexts.Count];

        for (var i = 0; i < pageTexts.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(PageSeparator);
            }

            starts[i] = builder.Length;
            builder.Append(pageTexts[i]);
            ends[i] = builder.Length;
        }

        return new PageMap(builder.ToString(), starts, ends);
    }

    /// <summary>
    /// Returns the 1-based page range covering <c>[start, end)</c>.
    /// Separator characters between pages are attributed to the later page
    /// for starts and to the earlier page for ends.
    /// </summary>
    public (int PageStart, int PageEnd) GetPageRange(int start, int end)
    {
        if (_pageStarts.Length == 0)
        {
            throw new InvalidOperationException("The document has no pages.");
        }

        if (start < 0 || end > Text.Length || end <= start)
        {
            throw new ArgumentOutOfRangeException(nameof(start), "The range must be non-empty and within the text.");
        }

        var pageStart = FindPageContaining(start);
        var pageEnd = FindPageContaining(end - 1);

        return (pageStart, Math.Max(pageStart, pageEnd));
    }

    private int FindPageContaining(int offset)
    {
        // Index of the last page whose start is <= offset.
        var index = Array.BinarySearch(_pageStarts, offset);
        if (index < 0)
        {
            index = ~index - 1;
        }

        if (index < 0)
        {
            return 1;
        }

        // Offset lies in the separator after page `index`: attribute it to the next page.
        if (offset >= _pageEnds[index] && index + 1 < _pageStarts.Length)
        {
            index++;
        }

        return index + 1;
    }
}
