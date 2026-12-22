namespace PrivateRag.Application.Ocr;

using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;

/// <summary>A detected table: which lines it covers and how many columns/rows it has.</summary>
public sealed record TableRegion(int FirstLine, int LastLine, int ColumnCount, int RowCount);

/// <summary>One reading-order line of a page. <see cref="Table"/> is set when the line is a row of a detected table.</summary>
public sealed record LayoutLine(IReadOnlyList<OcrWord> Words, IReadOnlyList<string> Cells, TableRegion? Table, int TableRow);

/// <summary>The reading-order lines of a page and its detected tables.</summary>
public sealed class TableLayout
{
    private readonly OcrOptions _options;

    internal TableLayout(IReadOnlyList<LayoutLine> lines, IReadOnlyList<TableRegion> tables, OcrOptions options)
    {
        Lines = lines;
        Tables = tables;
        _options = options;
    }

    public IReadOnlyList<LayoutLine> Lines { get; }

    public IReadOnlyList<TableRegion> Tables { get; }

    public bool HasTables => Tables.Count > 0;

    /// <summary>
    /// The page as plain text in reading order (lines top to bottom, words left to right),
    /// with each detected table written as a Markdown pipe table.
    /// </summary>
    public string ToText()
    {
        var output = new List<string>();
        TableRegion? open = null;

        foreach (var line in Lines)
        {
            if (line.Table is { } table)
            {
                if (!ReferenceEquals(open, table))
                {
                    output.Add(string.Empty);
                    open = table;
                }

                if (line.TableRow == 0)
                {
                    output.Add(RenderRow(line.Cells));
                    output.Add("|" + string.Concat(Enumerable.Repeat("---|", table.ColumnCount)));
                }
                else
                {
                    output.Add(RenderRow(line.Cells));
                }
            }
            else
            {
                open = null;
                output.Add(string.Join(' ', line.Words.Select(word => word.Text)));
            }
        }

        return string.Join('\n', output).Trim('\n');
    }

    private static string RenderRow(IReadOnlyList<string> cells) => "| " + string.Join(" | ", cells) + " |";
}

/// <summary>
/// Finds tables from word positions (ADR-0013): words are grouped into lines by vertical overlap,
/// a line is split into cells at wide horizontal gaps, and a table is a run of consecutive lines
/// (a header plus at least two rows) with the same number of column-aligned cells. Works the same for PDF text-layer words
/// (PdfPig, in points) and OCR words (Tesseract TSV, in pixels); only ratios are used.
/// Tables are detected per page; a table split over a page break becomes two tables.
/// </summary>
public static class TableDetector
{
    /// <summary>A header row plus at least two data rows; aligned label/value pairs are not tables.</summary>
    private const int MinTableRows = 3;

    public static TableLayout Analyze(IReadOnlyList<OcrWord> words, double pageWidth, OcrOptions options)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        var clean = words
            .Where(word => !string.IsNullOrWhiteSpace(word.Text) && word.Width > 0 && word.Height > 0)
            .OrderBy(word => word.Top)
            .ThenBy(word => word.Left)
            .ToList();

        if (clean.Count == 0 || pageWidth <= 0)
        {
            return new TableLayout([], [], options);
        }

        var lineHeight = Median(clean.Select(word => word.Height).ToList());
        var minGap = Math.Max(options.TableCellGapRatio * pageWidth, 1.5 * lineHeight);

        var rows = GroupIntoLines(clean, lineHeight)
            .Select(line => SplitCells(line, minGap))
            .ToList();

        var tables = options.TableDetectionEnabled
            ? FindTables(rows, lineHeight, options)
            : [];

        var lines = new List<LayoutLine>(rows.Count);
        foreach (var row in rows)
        {
            var table = tables.FirstOrDefault(t => row.Index >= t.FirstLine && row.Index <= t.LastLine);
            lines.Add(new LayoutLine(row.Words, row.Cells, table, table is null ? -1 : row.Index - table.FirstLine));
        }

        return new TableLayout(lines, tables, options);
    }

    private static List<Line> GroupIntoLines(List<OcrWord> words, double lineHeight)
    {
        var lines = new List<Line>();
        var current = new List<OcrWord> { words[0] };

        foreach (var word in words.Skip(1))
        {
            var top = current.Min(w => w.Top);
            var bottom = current.Max(w => w.Bottom);
            var overlap = Math.Min(bottom, word.Bottom) - Math.Max(top, word.Top);
            if (overlap >= 0.5 * Math.Min(word.Height, bottom - top))
            {
                current.Add(word);
            }
            else
            {
                lines.Add(new Line(lines.Count, current));
                current = [word];
            }
        }

        lines.Add(new Line(lines.Count, current));
        return lines;
    }

    private static Line SplitCells(Line line, double minGap)
    {
        var ordered = line.Words.OrderBy(word => word.Left).ToList();
        var cells = new List<List<OcrWord>> { new() { ordered[0] } };

        for (var i = 1; i < ordered.Count; i++)
        {
            var gap = ordered[i].Left - ordered[i - 1].Right;
            if (gap >= minGap)
            {
                cells.Add([]);
            }

            cells[^1].Add(ordered[i]);
        }

        var texts = cells.Select(cell => CleanCell(string.Join(' ', cell.Select(word => word.Text)))).ToList();
        return new Line(line.Index, ordered)
        {
            Cells = texts,
            CellStarts = cells.Select(cell => cell.Min(word => word.Left)).ToList(),
        };
    }

    private static List<TableRegion> FindTables(List<Line> rows, double lineHeight, OcrOptions options)
    {
        var tables = new List<TableRegion>();
        var i = 0;
        var tolerance = 2 * lineHeight;

        while (i < rows.Count)
        {
            var first = rows[i];
            if (!IsCandidate(first, options))
            {
                i++;
                continue;
            }

            var last = i;
            for (var j = i + 1; j < rows.Count && j - i < options.MaxTableRows; j++)
            {
                var next = rows[j];
                // j is always last + 1 here; the first line that does not continue the table ends it.
                if (!IsClose(rows[last], next, lineHeight) ||
                    !IsCandidate(next, options) ||
                    next.Cells.Count != first.Cells.Count ||
                    !IsAligned(first, next, tolerance))
                {
                    break;
                }

                last = j;
            }

            if (last - i + 1 >= MinTableRows)
            {
                tables.Add(new TableRegion(i, last, first.Cells.Count, last - i + 1));
                i = last + 1;
            }
            else
            {
                i++;
            }
        }

        return tables;
    }

    private static bool IsCandidate(Line line, OcrOptions options) =>
        line.Cells.Count >= 2 && line.Cells.Count <= options.MaxTableColumns && line.Cells.Any(cell => cell.Length > 0);

    private static bool IsAligned(Line first, Line next, double tolerance) =>
        first.CellStarts.Zip(next.CellStarts).All(pair => Math.Abs(pair.First - pair.Second) <= tolerance);

    private static bool IsClose(Line above, Line below, double lineHeight) =>
        below.Words.Min(word => word.Top) - above.Words.Max(word => word.Bottom) <= 3 * lineHeight;

    private static string CleanCell(string text) =>
        string.Join(' ', text.Replace("\t", " ", StringComparison.Ordinal).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Replace("|", "\\|", StringComparison.Ordinal);

    private static double Median(List<double> values)
    {
        var sorted = values.OrderBy(value => value).ToList();
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    private sealed class Line(int index, List<OcrWord> words)
    {
        public int Index { get; } = index;

        public List<OcrWord> Words { get; init; } = words;

        public List<string> Cells { get; init; } = [];

        public List<double> CellStarts { get; init; } = [];
    }
}
