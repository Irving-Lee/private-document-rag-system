namespace PrivateRag.Application.Abstractions;

/// <summary>A rendered PDF page as PNG bytes (1-based page number).</summary>
public sealed record RenderedPage(int PageNumber, byte[] Png, int WidthPixels, int HeightPixels);

/// <summary>Rasterises PDF pages so pages without a text layer can be OCR'd (ADR-0013).</summary>
public interface IPdfPageRenderer
{
    /// <summary>Renders the given 1-based pages of a PDF at the given resolution.</summary>
    Task<IReadOnlyList<RenderedPage>> RenderAsync(
        string absolutePdfPath,
        int dpi,
        IReadOnlyCollection<int> pageNumbers,
        CancellationToken cancellationToken = default);
}
