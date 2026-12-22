namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.Ocr;

/// <summary>Table detection from word positions (ADR-0013, D5). Coordinates are pixels on a 1000-wide page.</summary>
public sealed class TableDetectorTests
{
    private const double PageWidth = 1000;

    private static readonly OcrOptions Options = new() { TableCellGapRatio = 0.025, MaxTableColumns = 8, MaxTableRows = 100 };

    private static OcrWord Word(string text, double left, double top, double height = 20, double confidence = 95) =>
        new(left, top, text.Length * 10, height, confidence, text);

    private static List<OcrWord> Cells(double top, params (string Text, double Left)[] cells) =>
        cells.Select(cell => Word(cell.Text, cell.Left, top)).ToList();

    private static List<OcrWord> ThreeRowTable(double top) =>
    [
        .. Cells(top, ("Policy", 100), ("Excess", 500), ("Premium", 800)),
        .. Cells(top + 40, ("Home", 100), ("250", 500), ("14.50", 800)),
        .. Cells(top + 80, ("Bicycle", 100), ("100", 500), ("6.80", 800)),
    ];

    [Fact]
    public void Analyze_AlignedColumns_ProducesMarkdownTableInReadingOrder()
    {
        List<OcrWord> words = [.. Cells(50, ("Title", 100)), .. ThreeRowTable(150), .. Cells(400, ("Closing", 100))];

        var layout = TableDetector.Analyze(words, PageWidth, Options);

        Assert.True(layout.HasTables);
        var table = Assert.Single(layout.Tables);
        Assert.Equal((3, 3), (table.ColumnCount, table.RowCount));
        Assert.Equal(
            "Title\n\n| Policy | Excess | Premium |\n|---|---|---|\n| Home | 250 | 14.50 |\n| Bicycle | 100 | 6.80 |\nClosing",
            layout.ToText());
    }

    [Fact]
    public void Analyze_TextWordsWithinCells_AreJoinedWithSpaces()
    {
        List<OcrWord> words =
        [
            Word("Travel", 100, 0), Word("baggage", 175, 0), Word("75", 500, 0), Word("euro", 530, 0),
            Word("Home", 100, 40), Word("contents", 150, 40), Word("250", 500, 40), Word("euro", 530, 40),
            Word("Bicycle", 100, 80), Word("theft", 190, 80), Word("100", 500, 80), Word("euro", 530, 80),
        ];

        var layout = TableDetector.Analyze(words, PageWidth, Options);

        Assert.True(layout.HasTables);
        Assert.Contains("| Travel baggage | 75 euro |", layout.ToText());
        Assert.Contains("| Home contents | 250 euro |", layout.ToText());
    }

    [Fact]
    public void Analyze_NormalParagraph_IsNotATable()
    {
        var words = new List<OcrWord>();
        for (var row = 0; row < 5; row++)
        {
            for (var column = 0; column < 8; column++)
            {
                words.Add(Word("word", 100 + column * 45, row * 30));
            }
        }

        var layout = TableDetector.Analyze(words, PageWidth, Options);

        Assert.False(layout.HasTables);
        Assert.DoesNotContain("|", layout.ToText());
    }

    [Fact]
    public void Analyze_TwoColumnLetterLabelAndValuePairs_AreNotATable()
    {
        // A label/value letter: the values start at different positions, so the columns do not align.
        List<OcrWord> words =
        [
            .. Cells(0, ("Date:", 100), ("1 April 2025", 200)),
            .. Cells(40, ("Subject:", 100), ("Your rent", 230)),
            .. Cells(80, ("From:", 100), ("Example Rentals", 300)),
        ];

        Assert.False(TableDetector.Analyze(words, PageWidth, Options).HasTables);
    }

    [Fact]
    public void Analyze_TwoAlignedLinesOnly_IsNotATable()
    {
        List<OcrWord> words = [.. Cells(0, ("Name", 100), ("Value", 500), ("Total", 800)), .. Cells(40, ("Rent", 100), ("1,450", 500), ("Euro", 800))];

        Assert.False(TableDetector.Analyze(words, PageWidth, Options).HasTables);
    }

    [Fact]
    public void Analyze_RowWithDifferentColumnCount_SplitsIntoTwoTables()
    {
        List<OcrWord> words =
        [
            .. Cells(0, ("A", 100), ("B", 500)),
            .. Cells(40, ("1", 100), ("2", 500)),
            .. Cells(80, ("5", 100), ("6", 500)),
            .. Cells(120, ("Only one cell here", 100)),
            .. Cells(160, ("C", 100), ("D", 500)),
            .. Cells(200, ("3", 100), ("4", 500)),
            .. Cells(240, ("7", 100), ("8", 500)),
        ];

        var layout = TableDetector.Analyze(words, PageWidth, Options);

        Assert.Equal(2, layout.Tables.Count);
        Assert.Contains("Only one cell here", layout.ToText());
    }

    [Fact]
    public void Analyze_MoreColumnsThanAllowed_IsNotATable()
    {
        var words = new List<OcrWord>();
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 9; column++)
            {
                words.Add(Word("c", 50 + column * 100, row * 30));
            }
        }

        Assert.False(TableDetector.Analyze(words, PageWidth, new OcrOptions { TableCellGapRatio = 0.025, MaxTableColumns = 8 }).HasTables);
    }

    [Fact]
    public void Analyze_DetectionDisabled_KeepsPlainLines()
    {
        var layout = TableDetector.Analyze(ThreeRowTable(0), PageWidth, new OcrOptions { TableDetectionEnabled = false, TableCellGapRatio = 0.025 });

        Assert.False(layout.HasTables);
        Assert.Equal("Policy Excess Premium\nHome 250 14.50\nBicycle 100 6.80", layout.ToText());
    }

    [Fact]
    public void Analyze_PipeInCellText_IsEscaped()
    {
        List<OcrWord> words =
        [
            .. Cells(0, ("a|b", 100), ("c", 500)),
            .. Cells(40, ("d", 100), ("e", 500)),
            .. Cells(80, ("f", 100), ("g", 500)),
        ];

        Assert.Contains("| a\\|b | c |", TableDetector.Analyze(words, PageWidth, Options).ToText());
    }

    [Fact]
    public void Analyze_ShuffledWords_AreSortedIntoReadingOrder()
    {
        var words = ThreeRowTable(0);
        words.Reverse();

        var layout = TableDetector.Analyze(words, PageWidth, Options);

        Assert.StartsWith("| Policy | Excess | Premium |", layout.ToText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Analyze_EmptyInput_ReturnsNoLines()
    {
        var layout = TableDetector.Analyze([], PageWidth, Options);

        Assert.Empty(layout.Lines);
        Assert.Equal(string.Empty, layout.ToText());
    }

    [Fact]
    public void Analyze_RowsFarApart_AreNotOneTable()
    {
        List<OcrWord> words =
        [
            .. Cells(0, ("A", 100), ("B", 500)),
            .. Cells(400, ("1", 100), ("2", 500)),
            .. Cells(440, ("3", 100), ("4", 500)),
        ];

        Assert.False(TableDetector.Analyze(words, PageWidth, Options).HasTables);
    }
}
