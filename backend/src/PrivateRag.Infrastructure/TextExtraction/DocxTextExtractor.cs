namespace PrivateRag.Infrastructure.TextExtraction;

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using PrivateRag.Application.Abstractions;

/// <summary>
/// Reads a .docx file (Office Open XML, read with Microsoft's DocumentFormat.OpenXml; ADR-0014) into
/// Markdown-like text that <see cref="PrivateRag.Application.Chunks.StructureParser"/> understands:
/// Heading 1-6 styles become "#".."######", list paragraphs become "- " or "1. " items, and tables
/// become pipe tables. A Word file has no fixed pages (pagination depends on the viewer), so the
/// whole file is one page. Images, footnotes, text boxes, comments and tracked deletions are skipped.
/// </summary>
public static partial class DocxTextExtractor
{
    /// <summary>First bytes of an encrypted OOXML file, which Word stores as an OLE compound file.</summary>
    private static readonly byte[] OletSignature = [0xD0, 0xCF, 0x11, 0xE0];

    public static ExtractedPage Extract(string absoluteFilePath)
    {
        RejectCompoundFile(absoluteFilePath);

        try
        {
            using var document = WordprocessingDocument.Open(absoluteFilePath, false);
            var body = document.MainDocumentPart?.Document?.Body
                ?? throw new CorruptDocumentException("The file has no Word document body.");

            var builder = new StringBuilder();
            WriteBlocks(body.ChildElements, builder);
            var text = CollapseBlankLines(builder.ToString());
            return new ExtractedPage(1, text, PrivateRag.Domain.Enums.ExtractionMethod.Text);
        }
        catch (Exception exception) when (IsReadFailure(exception))
        {
            throw new CorruptDocumentException("The file could not be read as a Word document (.docx).", exception);
        }
    }

    /// <summary>
    /// Word stores encrypted files and old binary .doc files as OLE compound files (signature D0 CF 11 E0).
    /// Encrypted files contain an "EncryptionInfo" stream; their directory names are UTF-16LE.
    /// </summary>
    private static void RejectCompoundFile(string absoluteFilePath)
    {
        var head = new byte[8192];
        int read;
        using (var stream = File.OpenRead(absoluteFilePath))
        {
            read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        }

        if (read < OletSignature.Length || !head.AsSpan(0, OletSignature.Length).SequenceEqual(OletSignature))
        {
            return;
        }

        var encrypted = head.AsSpan(0, read).IndexOf(Encoding.Unicode.GetBytes("EncryptionInfo")) >= 0;
        throw encrypted
            ? new EncryptedDocumentException("The Word document is password-protected.")
            : new CorruptDocumentException("Old Word (.doc) documents are not supported; save the file as .docx.");
    }

    private static bool IsReadFailure(Exception exception) => exception is
        OpenXmlPackageException or FileFormatException or InvalidDataException or IOException
        or UnauthorizedAccessException or System.Xml.XmlException or ArgumentException;

    private static void WriteBlocks(IEnumerable<OpenXmlElement> blocks, StringBuilder builder)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Paragraph paragraph:
                    WriteParagraph(paragraph, builder);
                    break;
                case Table table:
                    WriteTable(table, builder);
                    break;
                case SdtBlock contentControl when contentControl.SdtContentBlock is { } content:
                    // Content controls (e.g. repeating sections, rich-text controls) wrap normal blocks.
                    WriteBlocks(content.ChildElements, builder);
                    break;
            }
        }
    }

    private static void WriteParagraph(Paragraph paragraph, StringBuilder builder)
    {
        var text = InlineText(paragraph).Trim();
        if (text.Length == 0)
        {
            builder.Append('\n');
            return;
        }

        var level = HeadingLevel(paragraph);
        if (level > 0)
        {
            builder.Append('#', level).Append(' ').Append(JoinLines(text, " ")).Append('\n');
            return;
        }

        if (paragraph.ParagraphProperties?.NumberingProperties is not null)
        {
            AppendListLines(text, "1. ", builder);
        }
        else if (IsListParagraph(paragraph))
        {
            AppendListLines(text, "- ", builder);
        }
        else
        {
            builder.Append(text).Append('\n');
        }
    }

    private static void AppendListLines(string text, string marker, StringBuilder builder)
    {
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            builder.Append(marker).Append(line).Append('\n');
        }
    }

    /// <summary>Heading level 1-6 from the paragraph style (Heading1..Heading6, Title) or outline level; 0 otherwise.</summary>
    private static int HeadingLevel(Paragraph paragraph)
    {
        var properties = paragraph.ParagraphProperties;
        var styleId = properties?.ParagraphStyleId?.Val?.Value;
        if (!string.IsNullOrEmpty(styleId))
        {
            var match = HeadingStyle().Match(styleId);
            if (match.Success)
            {
                var level = match.Groups["level"];
                return level.Success ? Math.Clamp(int.Parse(level.Value, CultureInfo.InvariantCulture), 1, 6) : 1;
            }
        }

        if (properties?.OutlineLevel?.Val?.Value is { } outline && outline is >= 0 and <= 5)
        {
            return outline + 1;
        }

        return 0;
    }

    private static bool IsListParagraph(Paragraph paragraph) =>
        string.Equals(paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value, "ListParagraph", StringComparison.OrdinalIgnoreCase);

    private static void WriteTable(Table table, StringBuilder builder)
    {
        var rows = new List<List<string>>();
        foreach (var row in table.ChildElements.OfType<TableRow>())
        {
            var cells = row.ChildElements.OfType<TableCell>().Select(CellText).ToList();
            if (cells.Any(cell => cell.Length > 0))
            {
                rows.Add(cells);
            }
        }

        if (rows.Count == 0)
        {
            return;
        }

        var columns = rows.Max(row => row.Count);
        foreach (var row in rows)
        {
            row.AddRange(Enumerable.Repeat(string.Empty, columns - row.Count));
        }

        AppendRow(rows[0], builder);
        builder.Append("| ").Append(string.Join(" | ", Enumerable.Repeat("---", columns))).Append(" |\n");
        foreach (var row in rows.Skip(1))
        {
            AppendRow(row, builder);
        }

        builder.Append('\n');
    }

    private static void AppendRow(List<string> cells, StringBuilder builder)
    {
        builder.Append("| ").Append(string.Join(" | ", cells)).Append(" |\n");
    }

    /// <summary>Cell text on one line; '|' would end a Markdown table cell, so it is written as '/'.</summary>
    private static string CellText(TableCell cell)
    {
        var parts = cell.ChildElements.OfType<Paragraph>().Select(paragraph => InlineText(paragraph));
        var text = string.Join(" ", parts).Replace('|', '/');
        return Whitespace().Replace(text, " ").Trim();
    }

    /// <summary>Visible text of a paragraph in document order; tabs and line breaks become spaces.</summary>
    private static string InlineText(Paragraph paragraph)
    {
        var builder = new StringBuilder();
        foreach (var element in paragraph.Descendants())
        {
            switch (element)
            {
                case Text text:
                    builder.Append(text.Text);
                    break;
                case TabChar:
                    builder.Append(' ');
                    break;
                case Break lineBreak when lineBreak.Type is null || lineBreak.Type.Value == BreakValues.TextWrapping:
                    builder.Append('\n');
                    break;
                case CarriageReturn:
                    builder.Append('\n');
                    break;
                case NoBreakHyphen:
                    builder.Append('-');
                    break;
            }
        }

        return builder.ToString();
    }

    private static string CollapseBlankLines(string text)
    {
        var builder = new StringBuilder(text.Length);
        var blank = 0;
        var started = false;
        foreach (var line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var trimmed = line.TrimEnd();
            blank = trimmed.Length == 0 ? blank + 1 : 0;
            if (trimmed.Length > 0)
            {
                started = true;
            }

            if (started && blank <= 1)
            {
                builder.Append(trimmed).Append('\n');
            }
        }

        return builder.ToString().TrimEnd('\n') is { Length: > 0 } result ? result + "\n" : string.Empty;
    }

    private static string JoinLines(string text, string separator) =>
        string.Join(separator, text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    // Word's built-in heading style ids are Heading1..Heading6 (and Title); the visible style name may be
    // translated. Files that do not use them are still recognised through the paragraph outline level.
    [GeneratedRegex(@"^(?:Heading\s*(?<level>[1-6])|Title)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeadingStyle();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
