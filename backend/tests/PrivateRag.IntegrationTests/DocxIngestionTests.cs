namespace PrivateRag.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

/// <summary>Word (.docx) files through the real pipeline (ADR-0014): headings, tables and broken files.</summary>
[Collection(ApiCollection.Name)]
public sealed class DocxIngestionTests
{
    private readonly ApiFixture _fixture;

    public DocxIngestionTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    private static Paragraph Para(string text, string? styleId = null)
    {
        var paragraph = new Paragraph();
        if (styleId is not null)
        {
            paragraph.ParagraphProperties = new ParagraphProperties(new ParagraphStyleId { Val = styleId });
        }

        paragraph.Append(new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve }));
        return paragraph;
    }

    private static TableCell Cell(string text) => new(Para(text));

    /// <summary>A small warranty document with a heading, a paragraph and a three-column table.</summary>
    private static byte[] WarrantyDocx(Guid marker)
    {
        var table = new Table(
            new TableRow(Cell("Part"), Cell("Covered years"), Cell("Limit")),
            new TableRow(Cell("Motor"), Cell("3"), Cell("180 euro")),
            new TableRow(Cell("Battery"), Cell("5"), Cell("220 euro")));

        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = document.AddMainDocumentPart();
            main.Document = new Document(new Body(
                Para("Warranty Terms", "Heading1"),
                Para($"Warranty for reference {marker}."),
                Para("Covered parts", "Heading2"),
                Para("The following parts are covered against defects in materials."),
                table,
                Para("Claims", "Heading2"),
                Para("Claims must be sent to the dealer within 14 days of the defect.")));
            main.Document.Save();
        }

        return stream.ToArray();
    }

    [Fact]
    public async Task Docx_WithHeadingsAndTable_IsReadyWithSectionsAndTableChunk()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var response = await TestApi.UploadAsync(client, "warranty.docx", WarrantyDocx(Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await TestApi.WaitForStatusAsync(client, id, "Ready");

        var document = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}");
        Assert.Equal(1, document.GetProperty("pageCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, document.GetProperty("warning").ValueKind);

        var content = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}/content");
        var page = content.GetProperty("pages")[0];
        Assert.Equal("Text", page.GetProperty("extractionMethod").GetString());
        Assert.Equal(JsonValueKind.Null, page.GetProperty("ocrConfidence").ValueKind);
        Assert.Contains("Claims must be sent to the dealer within 14 days", page.GetProperty("text").GetString());

        var chunks = (await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}/chunks")).GetProperty("items")
            .EnumerateArray().ToList();
        // A short document fits in one chunk that keeps the Word headings and the table together.
        var chunk = Assert.Single(chunks);
        var text = chunk.GetProperty("textContent").GetString();
        Assert.StartsWith("# Warranty Terms\n", text, StringComparison.Ordinal);
        Assert.Contains("## Claims", text);
        Assert.Contains("| Battery | 5 | 220 euro |", text);
        Assert.Contains("| --- | --- | --- |", text);
        Assert.Equal("Warranty Terms", chunk.GetProperty("sectionPath").GetString());
    }

    [Fact]
    public async Task Broken_Docx_IsQuarantinedWithClearMessageAndIsKept()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var response = await TestApi.UploadAsync(client, "broken.docx", "This is not a Word document."u8.ToArray());
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var document = await TestApi.WaitForStatusAsync(client, id, "Quarantined");
        var message = document.GetProperty("quarantineReason").GetString();
        Assert.Contains("could not be read", message);

        var content = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}/content");
        Assert.Equal(0, content.GetProperty("pages").GetArrayLength());
    }
}
