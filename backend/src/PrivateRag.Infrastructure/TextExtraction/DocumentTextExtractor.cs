using System.Text;
using PrivateRag.Application.Abstractions;
using UglyToad.PdfPig;

namespace PrivateRag.Infrastructure.TextExtraction;

public sealed class DocumentTextExtractor : ITextExtractor
{
    public async Task<string> ExtractAsync(
        string absoluteFilePath,
        string extension,
        CancellationToken cancellationToken = default)
    {
        return extension.ToLowerInvariant() switch
        {
            ".txt" or ".md" => await File.ReadAllTextAsync(
                absoluteFilePath,
                Encoding.UTF8,
                cancellationToken),

            ".pdf" => ExtractPdfText(absoluteFilePath),

            _ => throw new NotSupportedException(
                $"Text extraction is not supported for '{extension}'.")
        };
    }

    private static string ExtractPdfText(string absoluteFilePath)
    {
        using var pdf = PdfDocument.Open(absoluteFilePath);

        var builder = new StringBuilder();

        foreach (var page in pdf.GetPages())
        {
            if (!string.IsNullOrWhiteSpace(page.Text))
            {
                builder.AppendLine(page.Text);
            }
        }

        return builder.ToString();
    }
}
