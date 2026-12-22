namespace PrivateRag.IntegrationTests;

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PrivateRag.Api;
using PrivateRag.Application.Abstractions;

/// <summary>
/// OCR and table handling through the real pipeline (ADR-0013): scanned PDF, image, table PDF and the
/// low-confidence warning. The scanned samples come from samples/eval/docs (copied to TestData).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class OcrIngestionTests
{
    private readonly ApiFixture _fixture;

    public OcrIngestionTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    private static string Sample(string file) => Path.Combine(AppContext.BaseDirectory, "TestData", file);

    private static bool TesseractOnPath()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("tesseract") { ArgumentList = { "--version" }, RedirectStandardOutput = true });
            process!.WaitForExit(10_000);
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Sample bytes with a unique marker, so uploads in different tests are not deduplicated.</summary>
    private static async Task<byte[]> UniqueBytesAsync(string file)
    {
        var bytes = await File.ReadAllBytesAsync(Sample(file));
        if (file.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return [.. bytes, .. System.Text.Encoding.ASCII.GetBytes("\n%" + Guid.NewGuid().ToString("N"))];
        }

        using var bitmap = SkiaSharp.SKBitmap.Decode(bytes);
        bitmap.SetPixel(0, 0, new SkiaSharp.SKColor((byte)(Guid.NewGuid().ToByteArray()[0] % 200), 0, 0));
        using var png = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static async Task<Guid> UploadAndWaitAsync(HttpClient client, string file, string expectedStatus = "Ready")
    {
        var response = await TestApi.UploadAsync(client, file, await UniqueBytesAsync(file));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await TestApi.WaitForStatusAsync(client, id, expectedStatus);
        return id;
    }

    [Fact]
    public async Task ScannedPdf_IsOcredAndSearchableWithConfidence()
    {
        if (!_fixture.Available || !TesseractOnPath())
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var id = await UploadAndWaitAsync(client, "scanned-rent-notice.pdf");

        var document = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}");
        Assert.Equal(1, document.GetProperty("pageCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, document.GetProperty("warning").ValueKind);

        var content = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}/content");
        var page = content.GetProperty("pages")[0];
        Assert.Equal("Ocr", page.GetProperty("extractionMethod").GetString());
        Assert.InRange(page.GetProperty("ocrConfidence").GetDouble(), 60, 100);
        Assert.Contains("1,538 euro", page.GetProperty("text").GetString());

        var chunks = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}/chunks");
        Assert.Contains("1,538", chunks.GetProperty("items")[0].GetProperty("textContent").GetString());
    }

    [Fact]
    public async Task ImageWithTable_BecomesOneMarkdownTableChunk()
    {
        if (!_fixture.Available || !TesseractOnPath())
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var id = await UploadAndWaitAsync(client, "fleet-table.png");

        var content = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}/content");
        Assert.Equal("Ocr", content.GetProperty("pages")[0].GetProperty("extractionMethod").GetString());

        var text = string.Concat(
            (await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}/chunks")).GetProperty("items").EnumerateArray()
                .Select(chunk => chunk.GetProperty("textContent").GetString()));

        Assert.Contains("| Vehicle | Plate | Annual premium |\n|---|---|---|", text);
        Assert.Contains("| Van 2 | X-102-TS | 845 euro |", text);
        Assert.Contains("| Car 3 | X-103-TS | 610 euro |", text);
        Assert.Contains("31 December 2025", text);
    }

    [Fact]
    public async Task TextLayerPdfTable_IsKeptWholeInOneChunk()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var id = await UploadAndWaitAsync(client, "premium-table.pdf");

        var chunks = (await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}/chunks")).GetProperty("items");
        var text = string.Concat(chunks.EnumerateArray().Select(chunk => chunk.GetProperty("textContent").GetString()));

        Assert.Contains("| Bicycle theft | Theft outside the home | 100 euro | 6.80 euro |", text);
        Assert.Contains("| Travel baggage | Baggage up to 3,000 euro | 75 euro | 4.25 euro |", text);
        var tableChunk = chunks.EnumerateArray().Single(chunk => chunk.GetProperty("textContent").GetString()!.Contains("| Policy |", StringComparison.Ordinal));
        Assert.Contains("| Home contents |", tableChunk.GetProperty("textContent").GetString());
        Assert.Contains("| Travel baggage |", tableChunk.GetProperty("textContent").GetString());
    }

    [Fact]
    public async Task LowConfidenceOcr_SetsWarningButDocumentIsReady()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", _fixture.ConnectionString);
            builder.UseSetting("DocumentStorage:BasePath", Path.Combine(Path.GetTempPath(), "privaterag-it-ocr-" + Guid.NewGuid().ToString("N")));
            builder.UseSetting("Urls", "http://localhost:0");
            builder.UseSetting("Embedding:Enabled", "false");
            builder.UseSetting("Chat:Enabled", "false");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IOcrEngine>();
                services.AddSingleton<IOcrEngine>(new LowConfidenceOcr());
            });
        });

        using var client = factory.CreateClient();
        var response = await TestApi.UploadAsync(client, "blurry-letter.pdf", await UniqueBytesAsync("scanned-rent-notice.pdf"));
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var document = await TestApi.WaitForStatusAsync(client, id, "Ready");

        var warning = document.GetProperty("warning").GetString();
        Assert.NotNull(warning);
        Assert.Contains("lowest 42 %", warning);
        Assert.Contains("Check the original", warning);
    }

    [Fact]
    public async Task OcrDisabled_ScannedPdf_FailsWithInstructions()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var factory = _fixture.CreateApiWithoutEmbedding().WithWebHostBuilder(builder => builder.UseSetting("Ocr:Enabled", "false"));
        using var client = factory.CreateClient();
        var id = await UploadAndWaitAsync(client, "scanned-rent-notice.pdf", expectedStatus: "Failed");

        var document = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}");
        var message = document.GetProperty("errorMessage").GetString();
        Assert.Contains("Ocr:Enabled", message);
        Assert.Contains("docs/setup.md", message);
    }

    [Fact]
    public async Task OcrStatusEndpoint_ReportsTheTool()
    {
        using var client = _fixture.CreateClient();
        var status = await client.GetFromJsonAsync<JsonElement>("/api/system/ocr-status");

        Assert.True(status.GetProperty("enabled").GetBoolean());
        var available = status.GetProperty("available").GetBoolean();
        Assert.Equal(TesseractOnPath(), available);
        if (available)
        {
            Assert.StartsWith("tesseract", status.GetProperty("version").GetString());
        }

        Assert.Equal("eng", status.GetProperty("languages").GetString());
        // No executable path or other local detail is exposed.
        Assert.DoesNotContain("ExecutablePath", status.GetRawText());
        Assert.DoesNotContain("usr/bin", status.GetRawText());
    }

    [Fact]
    public async Task UploadConfig_AllowsImageFiles()
    {
        using var client = _fixture.CreateClient();
        var config = await client.GetFromJsonAsync<JsonElement>("/api/documents/config");

        var extensions = config.GetProperty("allowedExtensions").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains(".png", extensions);
        Assert.Contains(".jpg", extensions);
        Assert.Contains(".jpeg", extensions);
        Assert.Contains(".pdf", extensions);
    }

    /// <summary>Recognises fixed words with low confidence, enough for a two-row table.</summary>
    private sealed class LowConfidenceOcr : IOcrEngine
    {
        public Task<OcrResult> ReadAsync(string absoluteImagePath, CancellationToken cancellationToken = default)
        {
            Assert.True(File.Exists(absoluteImagePath));
            var words = new List<OcrWord>
            {
                new(100, 10, 60, 20, 50, "Rent"),
                new(100, 40, 60, 20, 44, "Notice"),
                new(300, 40, 60, 20, 32, "1,000"),
            };
            return Task.FromResult(new OcrResult("Rent\nNotice 1,000", words, 42));
        }

        public Task<OcrEngineInfo> CheckAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OcrEngineInfo(true, "fake", null));
    }
}
