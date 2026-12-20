namespace PrivateRag.Infrastructure.TextExtraction;

using System.Text;
using PrivateRag.Application.Abstractions;
using PrivateRag.Domain.Enums;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;

/// <summary>
/// Extracts text per page. Text and Markdown files are treated as a single
/// page. Line endings are normalised to "\n" for every format so downstream
/// cleaning and chunking see one consistent representation.
/// </summary>
public sealed class DocumentTextExtractor : ITextExtractor
{
    public Task<IReadOnlyList<ExtractedPage>> ExtractAsync(
        string absoluteFilePath,
        string extension,
        CancellationToken cancellationToken = default)
    {
        return extension.ToLowerInvariant() switch
        {
            ".txt" or ".md" => ExtractTextFileAsync(absoluteFilePath, cancellationToken),
            ".pdf" => Task.FromResult(ExtractPdfPages(absoluteFilePath, cancellationToken)),
            _ => throw new NotSupportedException($"Text extraction is not supported for '{extension}'.")
        };
    }

    private static async Task<IReadOnlyList<ExtractedPage>> ExtractTextFileAsync(
        string absoluteFilePath,
        CancellationToken cancellationToken)
    {
        var text = await File.ReadAllTextAsync(absoluteFilePath, Encoding.UTF8, cancellationToken);
        return [new ExtractedPage(1, NormalizeNewLines(text), ExtractionMethod.Text)];
    }

    private static IReadOnlyList<ExtractedPage> ExtractPdfPages(
        string absoluteFilePath,
        CancellationToken cancellationToken)
    {
        try
        {
            using var pdf = PdfDocument.Open(absoluteFilePath);
            var pages = new List<ExtractedPage>(pdf.NumberOfPages);

            foreach (var page in pdf.GetPages())
            {
                cancellationToken.ThrowIfCancellationRequested();
                pages.Add(new ExtractedPage(page.Number, NormalizeNewLines(page.Text), ExtractionMethod.Text));
            }

            return pages;
        }
        catch (PdfDocumentEncryptedException exception)
        {
            throw new EncryptedDocumentException("The PDF is password-protected.", exception);
        }
    }

    private static string NormalizeNewLines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
}
