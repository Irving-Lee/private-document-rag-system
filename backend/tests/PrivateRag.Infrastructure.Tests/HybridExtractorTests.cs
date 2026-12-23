namespace PrivateRag.Infrastructure.Tests;

using Microsoft.Extensions.Options;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;
using PrivateRag.Domain.Enums;
using PrivateRag.Infrastructure.TextExtraction;
using SkiaSharp;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

/// <summary>Hybrid per-page extraction and table output (ADR-0013). Uses fakes for OCR and rendering.</summary>
public sealed class HybridExtractorTests : IDisposable
{
    internal sealed class FakeOcr : IOcrEngine
    {
        public int Calls { get; private set; }

        public double Confidence { get; set; } = 91.5;

        public Task<OcrResult> ReadAsync(string absoluteImagePath, CancellationToken cancellationToken = default)
        {
            Calls++;
            Assert.True(File.Exists(absoluteImagePath), "the image must exist while OCR runs");
            var words = new List<OcrWord>
            {
                new(100, 10, 60, 20, 95, "Fleet"),
                new(100, 40, 40, 20, 94, "Van"),
                new(300, 40, 40, 20, 93, "820"),
                new(100, 70, 40, 20, 90, "Car"),
                new(300, 70, 40, 20, 88, "610"),
                new(100, 100, 40, 20, 89, "Bike"),
                new(300, 100, 40, 20, 87, "410"),
            };
            return Task.FromResult(new OcrResult("Fleet\nVan 820\nCar 610\nBike 410", words, Confidence));
        }

        public Task<OcrEngineInfo> CheckAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new OcrEngineInfo(true, "fake", null));
    }

    internal sealed class FakeRenderer : IPdfPageRenderer
    {
        public List<int> Requested { get; } = [];

        public Task<IReadOnlyList<RenderedPage>> RenderAsync(string absolutePdfPath, int dpi, IReadOnlyCollection<int> pageNumbers, CancellationToken cancellationToken = default)
        {
            Requested.AddRange(pageNumbers);
            return Task.FromResult<IReadOnlyList<RenderedPage>>(pageNumbers
                .Select(number => new RenderedPage(number, TinyPng(), 1654, 2339))
                .ToList());
        }
    }

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "privaterag-ocr-test-" + Guid.NewGuid().ToString("N"));

    public HybridExtractorTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static byte[] TinyPng()
    {
        using var bitmap = new SKBitmap(10, 10);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    /// <summary>One page with the given text lines placed at (x, y) in PDF points (origin bottom-left).</summary>
    private string Pdf(params (string Text, double X, double Y)[] lines)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(PageSize.A4);
        foreach (var (text, x, y) in lines)
        {
            page.AddText(text, 12, new PdfPoint(x, y), font);
        }

        return Write(Guid.NewGuid().ToString("N") + ".pdf", builder.Build());
    }

    private static DocumentTextExtractor Extractor(FakeOcr ocr, FakeRenderer renderer, OcrOptions? options = null) =>
        new(Options.Create(options ?? new OcrOptions()), ocr, renderer);

    [Fact]
    public async Task PdfPageWithoutText_IsRenderedAndOcred()
    {
        var ocr = new FakeOcr();
        var renderer = new FakeRenderer();
        var path = Pdf(("Hi", 50, 700));

        var pages = await Extractor(ocr, renderer).ExtractAsync(path, ".pdf");

        var page = Assert.Single(pages);
        Assert.Equal(ExtractionMethod.Ocr, page.Method);
        Assert.Equal(91.5, page.OcrConfidence);
        Assert.Equal([1], renderer.Requested);
        Assert.Contains("| Van | 820 |", page.Text);
        Assert.Contains("| Car | 610 |\n| Bike | 410 |", page.Text);
    }

    [Fact]
    public void TemporaryImage_IsDeletedAfterUse()
    {
        var path = TemporaryImage.Write([1, 2, 3]);

        Assert.True(File.Exists(path));
        Assert.EndsWith(".png", path);
        TemporaryImage.Delete(path);
        Assert.False(File.Exists(path));
        TemporaryImage.Delete(path); // deleting twice is harmless
    }

    [Fact]
    public async Task PdfPageWithTextLayer_IsNotOcred()
    {
        var ocr = new FakeOcr();
        var renderer = new FakeRenderer();
        var path = Pdf(("This page has a real text layer with enough characters.", 50, 700));

        var pages = await Extractor(ocr, renderer).ExtractAsync(path, ".pdf");

        Assert.Equal(ExtractionMethod.Text, Assert.Single(pages).Method);
        Assert.Equal(0, ocr.Calls);
        Assert.Empty(renderer.Requested);
    }

    [Fact]
    public async Task PdfPageWithTextLayerTable_IsWrittenAsMarkdownTable()
    {
        var path = Pdf(
            ("Policy", 50, 700), ("Excess", 250, 700), ("Premium", 450, 700),
            ("Home", 50, 680), ("250", 250, 680), ("14.50", 450, 680),
            ("Bicycle", 50, 660), ("100", 250, 660), ("6.80", 450, 660));

        var page = Assert.Single(await Extractor(new FakeOcr(), new FakeRenderer()).ExtractAsync(path, ".pdf"));

        Assert.Equal(ExtractionMethod.Text, page.Method);
        Assert.Contains("| Policy | Excess | Premium |\n|---|---|---|\n| Home | 250 | 14.50 |\n| Bicycle | 100 | 6.80 |", page.Text);
    }

    [Fact]
    public async Task PdfPageWithTextLayerWithoutTable_KeepsTheTextLayerText()
    {
        var path = Pdf(("One paragraph line with enough characters to skip OCR.", 50, 700), ("A second line.", 50, 680));

        var page = Assert.Single(await Extractor(new FakeOcr(), new FakeRenderer()).ExtractAsync(path, ".pdf"));

        Assert.DoesNotContain("|", page.Text);
        Assert.Contains("second line", page.Text);
    }

    [Fact]
    public async Task ImageFile_IsOneOcrPage()
    {
        var ocr = new FakeOcr();
        var path = Write("table.png", TinyPng());

        var page = Assert.Single(await Extractor(ocr, new FakeRenderer()).ExtractAsync(path, ".png"));

        Assert.Equal((1, ExtractionMethod.Ocr), (page.PageNumber, page.Method));
        Assert.Equal(91.5, page.OcrConfidence);
    }

    [Fact]
    public async Task ImageWithoutOcr_ReturnsEmptyPageSoTheProcessorCanExplain()
    {
        var ocr = new FakeOcr();
        var path = Write("table.jpg", TinyPng());

        var page = Assert.Single(await Extractor(ocr, new FakeRenderer(), new OcrOptions { Enabled = false }).ExtractAsync(path, ".JPG"));

        Assert.Equal(string.Empty, page.Text);
        Assert.Equal(0, ocr.Calls);
    }

    [Fact]
    public async Task PdfWithoutOcr_KeepsEmptyTextPagesWithoutRendering()
    {
        var renderer = new FakeRenderer();
        var path = Pdf(("Hi", 50, 700));

        var page = Assert.Single(await Extractor(new FakeOcr(), renderer, new OcrOptions { Enabled = false }).ExtractAsync(path, ".pdf"));

        Assert.Equal(ExtractionMethod.Text, page.Method);
        Assert.Empty(renderer.Requested);
    }

    [Fact]
    public async Task TooManyScannedPages_ThrowsOcrLimitException()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        builder.AddPage(PageSize.A4).AddText("x", 12, new PdfPoint(50, 700), font);
        builder.AddPage(PageSize.A4).AddText("y", 12, new PdfPoint(50, 700), font);
        var path = Write("two.pdf", builder.Build());

        var exception = await Assert.ThrowsAsync<OcrLimitException>(() =>
            Extractor(new FakeOcr(), new FakeRenderer(), new OcrOptions { MaxPages = 1 }).ExtractAsync(path, ".pdf"));

        Assert.Equal((2, 1), (exception.PagesNeedingOcr, exception.Limit));
    }

    [Fact]
    public async Task PdfiumRenderer_RendersPageAsPng()
    {
        var path = Pdf(("Hello", 50, 700));

        var page = Assert.Single(await new PdfiumPageRenderer().RenderAsync(path, 100, [1]));

        Assert.Equal(1, page.PageNumber);
        Assert.Equal(0x89, page.Png[0]);
        Assert.Equal("PNG", System.Text.Encoding.ASCII.GetString(page.Png, 1, 3));
        Assert.InRange(page.WidthPixels, 800, 850); // A4 at 100 dpi ≈ 827 px
        using var decoded = SKBitmap.Decode(page.Png);
        Assert.NotNull(decoded);
    }
}

/// <summary>Real Tesseract on a real image-only PDF (ADR-0013). Opt-in: PRIVATERAG_OCR_TEST=1 and Tesseract installed.</summary>
public sealed class LiveOcrTests
{
    [Fact]
    public async Task Live_Tesseract_ReadsTheScannedRentNotice()
    {
        if (Environment.GetEnvironmentVariable("PRIVATERAG_OCR_TEST") != "1")
        {
            // Opt-in only: needs Tesseract on PATH (docs/setup.md).
            return;
        }

        var page = Assert.Single(await new DocumentTextExtractor().ExtractAsync(FindSample("scanned-rent-notice.pdf"), ".pdf"));

        Assert.Equal(ExtractionMethod.Ocr, page.Method);
        Assert.True(page.OcrConfidence >= 90, $"confidence {page.OcrConfidence}");
        Assert.Contains("1,538 euro", page.Text);
        Assert.Contains("25 euro", page.Text);
    }

    private static string FindSample(string file)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "samples", "eval", "docs", file);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(file);
    }
}
