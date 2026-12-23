namespace PrivateRag.Infrastructure.Tests;

using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;
using PrivateRag.Domain.Enums;
using PrivateRag.Infrastructure.TextExtraction;

/// <summary>Word (.docx) extraction (ADR-0014). Files are built with the OpenXml SDK in a temp directory.</summary>
public sealed class DocxTextExtractorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "privaterag-docx-" + Guid.NewGuid().ToString("N"));

    public DocxTextExtractorTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string PathFor(string name) => Path.Combine(_directory, name);

    private string WriteDocx(params OpenXmlElement[] blocks)
    {
        var path = PathFor(Guid.NewGuid().ToString("N") + ".docx");
        using (var document = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document))
        {
            var main = document.AddMainDocumentPart();
            main.Document = new Document(new Body(blocks));
            main.Document.Save();
        }

        return path;
    }

    private static Paragraph Para(params OpenXmlElement[] children) => new(children);

    private static Paragraph Heading(string styleId, string text) =>
        Para(new ParagraphProperties(new ParagraphStyleId { Val = styleId }), Run(text));

    private static Run Run(string text) => new(new Text(text) { Space = SpaceProcessingModeValues.Preserve });

    [Fact]
    public void Headings_Styles_And_Outline_Levels_Become_Markdown_Headings()
    {
        var path = WriteDocx(
            Heading("Title", "Employee Handbook"),
            Heading("Heading2", "Leave"),
            Heading("Heading3", "Annual leave"),
            Para(new ParagraphProperties(new OutlineLevel { Val = 0 }), Run("Benefits")),
            Para(Run("You have 25 days of leave per year.")));

        var page = DocxTextExtractor.Extract(path);

        Assert.Equal(1, page.PageNumber);
        Assert.Equal(ExtractionMethod.Text, page.Method);
        Assert.Equal(
            "# Employee Handbook\n## Leave\n### Annual leave\n# Benefits\nYou have 25 days of leave per year.\n",
            page.Text);
    }

    [Fact]
    public void Tables_Become_Pipe_Tables_With_Ragged_Rows_Padded()
    {
        var cellWithPipe = new TableCell(Para(Run("North | South")), Para(Run("(two offices)")));
        var table = new Table(
            new TableRow(new TableCell(Para(Run("Region"))), new TableCell(Para(Run("Office")))),
            new TableRow(cellWithPipe, new TableCell(Para(Run("Ghent")))),
            new TableRow(new TableCell(Para(Run("West")))));

        var page = DocxTextExtractor.Extract(WriteDocx(table));

        Assert.Equal(
            "| Region | Office |\n| --- | --- |\n| North / South (two offices) | Ghent |\n| West |  |\n",
            page.Text);
    }

    [Fact]
    public void Lists_Become_Markdown_List_Items()
    {
        var path = WriteDocx(
            Para(new ParagraphProperties(new NumberingProperties(new NumberingLevelReference { Val = 0 }, new NumberingId { Val = 1 })), Run("Submit the form.")),
            Para(new ParagraphProperties(new ParagraphStyleId { Val = "ListParagraph" }), Run("Keep a copy.")));

        var text = DocxTextExtractor.Extract(path).Text;

        Assert.Equal("1. Submit the form.\n- Keep a copy.\n", text);
    }

    [Fact]
    public void Content_Controls_Tabs_Breaks_And_Empty_Paragraphs_Are_Handled()
    {
        var contentControl = new SdtBlock(new SdtProperties(), new SdtContentBlock(
            Para(Run("Inside the control.")),
            // Word only allows breaks and tabs inside a run.
            Para(Run("Line one"), new Run(new Break()), Run("line two"), new Run(new TabChar()), Run("after tab"))));
        var path = WriteDocx(Para(), Para(), Para(Run("First.")), contentControl, Para());

        var text = DocxTextExtractor.Extract(path).Text;

        Assert.Equal("First.\nInside the control.\nLine one\nline two after tab\n", text);
    }

    [Fact]
    public void Tracked_Deletions_Are_Skipped()
    {
        var deleted = new DeletedRun(new DeletedText("old price 900 euro"));
        var path = WriteDocx(Para(Run("Price 1,000 euro "), deleted));

        Assert.Equal("Price 1,000 euro\n", DocxTextExtractor.Extract(path).Text);
    }

    [Fact]
    public void Empty_Document_Extracts_No_Text()
    {
        Assert.Equal(string.Empty, DocxTextExtractor.Extract(WriteDocx(Para(Run("  ")))).Text);
    }

    [Fact]
    public async Task Extractor_Routes_Docx_As_One_Text_Page()
    {
        var path = WriteDocx(Para(Run("Warranty terms apply.")));
        var extractor = new DocumentTextExtractor(
            Options.Create(new OcrOptions()), new HybridExtractorTests.FakeOcr(), new HybridExtractorTests.FakeRenderer());

        var pages = await extractor.ExtractAsync(path, ".DOCX");

        var page = Assert.Single(pages);
        Assert.Equal("Warranty terms apply.\n", page.Text);
        Assert.Equal(ExtractionMethod.Text, page.Method);
    }

    [Fact]
    public void File_That_Is_Not_A_Zip_Is_Reported_As_Corrupt()
    {
        var path = PathFor("fake.docx");
        File.WriteAllText(path, "This is not a Word document.");

        Assert.Throws<CorruptDocumentException>(() => DocxTextExtractor.Extract(path));
    }

    [Fact]
    public void Truncated_Word_File_Is_Reported_As_Corrupt()
    {
        var valid = File.ReadAllBytes(WriteDocx(Para(Run("Text"))));
        var path = PathFor("truncated.docx");
        File.WriteAllBytes(path, valid[..(valid.Length / 2)]);

        Assert.Throws<CorruptDocumentException>(() => DocxTextExtractor.Extract(path));
    }

    [Fact]
    public void Password_Protected_Word_File_Is_Reported_As_Encrypted()
    {
        // Word stores an encrypted .docx as an OLE compound file (signature D0 CF 11 E0 A1 B1 1A E1)
        // with an "EncryptionInfo" stream name in its UTF-16LE directory.
        var path = PathFor("encrypted.docx");
        File.WriteAllBytes(path, [.. CompoundFile(), .. System.Text.Encoding.Unicode.GetBytes("EncryptionInfo"), 0, 0]);

        Assert.Throws<EncryptedDocumentException>(() => DocxTextExtractor.Extract(path));
    }

    [Fact]
    public void Old_Binary_Doc_Is_Reported_With_Save_As_Docx()
    {
        var path = PathFor("old.doc");
        File.WriteAllBytes(path, [.. CompoundFile(), .. System.Text.Encoding.Unicode.GetBytes("WordDocument"), 0, 0]);

        var exception = Assert.Throws<CorruptDocumentException>(() => DocxTextExtractor.Extract(path));
        Assert.Contains(".docx", exception.Message);
    }

    private static byte[] CompoundFile() => [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, .. new byte[504]];
}
