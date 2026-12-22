namespace PrivateRag.Infrastructure.TextExtraction;

using PDFtoImage;
using PrivateRag.Application.Abstractions;
using SkiaSharp;

/// <summary>
/// Renders PDF pages with PDFtoImage (Google's PDFium native library, shipped for Windows, macOS and
/// Linux x64/arm64 by the PDFtoImage package). Used only for pages that need OCR.
/// </summary>
public sealed class PdfiumPageRenderer : IPdfPageRenderer
{
    public Task<IReadOnlyList<RenderedPage>> RenderAsync(
        string absolutePdfPath,
        int dpi,
        IReadOnlyCollection<int> pageNumbers,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(absolutePdfPath);
        ArgumentNullException.ThrowIfNull(pageNumbers);
        ArgumentOutOfRangeException.ThrowIfLessThan(dpi, 72);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(dpi, 600);

        // PDFium is synchronous; keep it off the ingestion worker's async path.
        return Task.Run(() => Render(absolutePdfPath, dpi, pageNumbers, cancellationToken), cancellationToken);
    }

    private static IReadOnlyList<RenderedPage> Render(
        string absolutePdfPath,
        int dpi,
        IReadOnlyCollection<int> pageNumbers,
        CancellationToken cancellationToken)
    {
        var pdf = File.ReadAllBytes(absolutePdfPath);
        var rendered = new List<RenderedPage>(pageNumbers.Count);

        foreach (var pageNumber in pageNumbers.Order())
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);

            // PDFtoImage supports Windows, macOS and Linux (x64/arm64) for this target framework;
            // the API is platform-annotated, so the analyzer check is suppressed here.
#pragma warning disable CA1416
            using var bitmap = Conversion.ToImage(pdf, page: pageNumber - 1, password: null, options: new RenderOptions(Dpi: dpi));
#pragma warning restore CA1416
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            rendered.Add(new RenderedPage(pageNumber, png.ToArray(), bitmap.Width, bitmap.Height));
        }

        return rendered;
    }
}
