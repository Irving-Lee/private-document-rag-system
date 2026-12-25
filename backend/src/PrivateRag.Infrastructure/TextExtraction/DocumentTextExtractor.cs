namespace PrivateRag.Infrastructure.TextExtraction;

using System.Text;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.Ocr;
using PrivateRag.Domain.Enums;
using PrivateRag.Infrastructure.Ocr;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Exceptions;

/// <summary>
/// Hybrid per-page extraction (ADR-0013). Text and Markdown files are one page. Word files (.docx)
/// are read by <see cref="DocxTextExtractor"/> (ADR-0014) as one page. PDF pages with a text layer
/// are used as they are; pages with fewer than <c>Ocr:MinTextCharacters</c> characters are rendered
/// and OCR'd. Images are one OCR page. Line endings are normalised to "\n" everywhere.
/// When tables are detected (from word positions), the page text is written in reading order with
/// each table as a Markdown pipe table, which <see cref="PrivateRag.Application.Chunks.StructureParser"/>
/// already recognises; pages without tables keep the text layer exactly as before.
/// </summary>
public sealed class DocumentTextExtractor : ITextExtractor
{
    private readonly IOcrEngine _ocrEngine;
    private readonly IPdfPageRenderer _pageRenderer;
    private readonly OcrOptions _options;

    /// <summary>Default configuration with the local Tesseract engine (used by the evaluation runner and tests).</summary>
    public DocumentTextExtractor()
        : this(Options.Create(new OcrOptions()), new TesseractOcrEngine(Options.Create(new OcrOptions()), new ProcessRunner()), new PdfiumPageRenderer())
    {
    }

    public DocumentTextExtractor(IOptions<OcrOptions> ocrOptions, IOcrEngine ocrEngine, IPdfPageRenderer pageRenderer)
    {
        ArgumentNullException.ThrowIfNull(ocrOptions);
        _options = ocrOptions.Value;
        _options.Validate();
        _ocrEngine = ocrEngine;
        _pageRenderer = pageRenderer;
    }

    public async Task<IReadOnlyList<ExtractedPage>> ExtractAsync(
        string absoluteFilePath,
        string extension,
        CancellationToken cancellationToken = default)
    {
        var normalizedExtension = extension.ToLowerInvariant();

        if (normalizedExtension is ".txt" or ".md")
        {
            return await ExtractTextFileAsync(absoluteFilePath, cancellationToken);
        }

        if (normalizedExtension == ".docx")
        {
            cancellationToken.ThrowIfCancellationRequested();
            return [DocxTextExtractor.Extract(absoluteFilePath)];
        }

        if (normalizedExtension == ".pdf")
        {
            return await ExtractPdfAsync(absoluteFilePath, cancellationToken);
        }

        if (OcrOptions.ImageExtensions.Contains(normalizedExtension))
        {
            // Without OCR there is nothing to read; the empty page makes the processor report it.
            return _options.Enabled
                ? [await ExtractImagePageAsync(absoluteFilePath, cancellationToken)]
                : [new ExtractedPage(1, string.Empty, ExtractionMethod.Text)];
        }

        throw new NotSupportedException($"Text extraction is not supported for '{extension}'.");
    }

    private static async Task<IReadOnlyList<ExtractedPage>> ExtractTextFileAsync(
        string absoluteFilePath,
        CancellationToken cancellationToken)
    {
        var text = await File.ReadAllTextAsync(absoluteFilePath, Encoding.UTF8, cancellationToken);
        return [new ExtractedPage(1, NormalizeNewLines(text), ExtractionMethod.Text)];
    }

    private async Task<IReadOnlyList<ExtractedPage>> ExtractPdfAsync(string absoluteFilePath, CancellationToken cancellationToken)
    {
        List<Page> pages;
        var texts = new List<string>();
        var wordBoxes = new List<List<OcrWord>>();

        try
        {
            using var pdf = PdfDocument.Open(absoluteFilePath);
            pages = pdf.GetPages().ToList();

            foreach (var page in pages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                texts.Add(NormalizeNewLines(page.Text));
                wordBoxes.Add(_options.TableDetectionEnabled ? ReadWords(page) : []);
            }
        }
        catch (PdfDocumentEncryptedException exception)
        {
            throw new EncryptedDocumentException("The PDF is password-protected.", exception);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Vault §5.2: a damaged or fake PDF is unreadable; it is quarantined (ADR-0017).
            throw new CorruptDocumentException("The PDF could not be read: it is damaged or not a valid PDF.", exception);
        }

        var needsOcr = Enumerable.Range(0, pages.Count)
            .Where(index => CountNonWhitespace(texts[index]) < _options.MinTextCharacters)
            .Select(index => index + 1)
            .ToList();

        if (needsOcr.Count > _options.MaxPages)
        {
            throw new OcrLimitException(needsOcr.Count, _options.MaxPages);
        }

        var rendered = needsOcr.Count > 0 && _options.Enabled
            ? (await _pageRenderer.RenderAsync(absoluteFilePath, _options.RenderDpi, needsOcr, cancellationToken)).ToDictionary(page => page.PageNumber)
            : new Dictionary<int, RenderedPage>();

        var result = new List<ExtractedPage>(pages.Count);
        for (var index = 0; index < pages.Count; index++)
        {
            var pageNumber = index + 1;

            if (!rendered.TryGetValue(pageNumber, out var image))
            {
                var text = texts[index];
                if (_options.TableDetectionEnabled)
                {
                    var layout = TableDetector.Analyze(wordBoxes[index], pages[index].Width, _options);
                    text = layout.HasTables ? NormalizeNewLines(layout.ToText()) : text;
                }

                result.Add(new ExtractedPage(pageNumber, text, ExtractionMethod.Text));
                continue;
            }

            result.Add(await OcrImageAsync(image, pageNumber, cancellationToken));
        }

        return result;
    }

    private async Task<ExtractedPage> ExtractImagePageAsync(string absoluteFilePath, CancellationToken cancellationToken)
    {
        var png = await File.ReadAllBytesAsync(absoluteFilePath, cancellationToken);
        using var image = SkiaSharp.SKBitmap.Decode(png)
            ?? throw new InvalidOperationException("The image could not be decoded.");
        return await OcrImageAsync(new RenderedPage(1, png, image.Width, image.Height), 1, cancellationToken);
    }

    private async Task<ExtractedPage> OcrImageAsync(RenderedPage image, int pageNumber, CancellationToken cancellationToken)
    {
        var temporaryPath = TemporaryImage.Write(image.Png);
        try
        {
            var ocr = await _ocrEngine.ReadAsync(temporaryPath, cancellationToken);

            if (!_options.TableDetectionEnabled)
            {
                return new ExtractedPage(pageNumber, NormalizeNewLines(ocr.Text), ExtractionMethod.Ocr, ocr.Confidence);
            }

            var layout = TableDetector.Analyze(ocr.Words, image.WidthPixels, _options);
            var text = layout.Lines.Count > 0 ? layout.ToText() : ocr.Text;
            return new ExtractedPage(pageNumber, NormalizeNewLines(text), ExtractionMethod.Ocr, ocr.Confidence);
        }
        finally
        {
            TemporaryImage.Delete(temporaryPath);
        }
    }

    /// <summary>Word boxes in top-left-origin coordinates (PdfPig measures from the bottom-left).</summary>
    private static List<OcrWord> ReadWords(Page page)
    {
        var words = new List<OcrWord>();
        foreach (var word in page.GetWords())
        {
            if (string.IsNullOrWhiteSpace(word.Text))
            {
                continue;
            }

            var box = word.BoundingBox;
            words.Add(new OcrWord(box.Left, page.Height - box.Top, box.Width, box.Height, 100, word.Text));
        }

        return words;
    }

    internal static int CountNonWhitespace(string text) => text.Count(character => !char.IsWhiteSpace(character));

    private static string NormalizeNewLines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
}
