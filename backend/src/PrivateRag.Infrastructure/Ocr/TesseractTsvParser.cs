namespace PrivateRag.Infrastructure.Ocr;

using System.Globalization;
using PrivateRag.Application.Abstractions;

/// <summary>
/// Parses Tesseract's TSV output (<c>tesseract image - tsv</c>): one header line and one row per
/// structural element. Rows at level 5 are words with left, top, width, height, confidence and text.
/// Text lines are rebuilt from block/paragraph/line numbers; words with confidence -1 are dropped.
/// </summary>
public static class TesseractTsvParser
{
    private const int WordLevel = 5;
    private const int ColumnCount = 12;

    public static OcrResult Parse(string tsv)
    {
        ArgumentNullException.ThrowIfNull(tsv);

        var words = new List<OcrWord>();
        var lines = new List<(int Block, int Paragraph, int Line, string Text)>();

        foreach (var row in tsv.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var columns = row.TrimEnd('\r').Split('\t');
            if (columns.Length < ColumnCount || !int.TryParse(columns[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var level) || level != WordLevel)
            {
                continue;
            }

            var wordText = string.Join('\t', columns.Skip(ColumnCount - 1)).Trim();
            if (wordText.Length == 0)
            {
                continue;
            }

            // Columns: level, page_num, block_num, par_num, line_num, word_num, left, top, width, height, conf, text.
            if (!TryReadInt(columns, 2, out var block) || !TryReadInt(columns, 3, out var paragraph) || !TryReadInt(columns, 4, out var line) ||
                !TryReadDouble(columns, 6, out var left) || !TryReadDouble(columns, 7, out var top) ||
                !TryReadDouble(columns, 8, out var width) || !TryReadDouble(columns, 9, out var height) || !TryReadDouble(columns, 10, out var confidence))
            {
                continue;
            }

            words.Add(new OcrWord(left, top, width, height, confidence, wordText));
            lines.Add((block, paragraph, line, wordText));
        }

        var text = string.Join('\n', lines
            .GroupBy(item => (item.Block, item.Paragraph, item.Line))
            .OrderBy(group => group.Key.Block).ThenBy(group => group.Key.Paragraph).ThenBy(group => group.Key.Line)
            .Select(group => string.Join(' ', group.Select(item => item.Text))));

        double? mean = words.Count == 0 ? null : Math.Round(words.Average(word => word.Confidence), 1);
        return new OcrResult(text, words, mean);
    }

    private static bool TryReadInt(string[] columns, int index, out int value) =>
        int.TryParse(columns[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private static bool TryReadDouble(string[] columns, int index, out double value) =>
        double.TryParse(columns[index], NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
