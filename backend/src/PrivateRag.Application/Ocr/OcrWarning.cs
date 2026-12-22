namespace PrivateRag.Application.Ocr;

using System.Globalization;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;
using PrivateRag.Domain.Enums;

/// <summary>
/// Builds the user-facing warning for documents whose OCR pages were recognised poorly
/// (ADR-0013, D6). The document still becomes Ready; the warning tells the user to check
/// the original before relying on answers from those pages.
/// </summary>
public static class OcrWarning
{
    public static string? Build(IEnumerable<ExtractedPage> pages, double threshold)
    {
        ArgumentNullException.ThrowIfNull(pages);

        var low = pages
            .Where(page => page.Method == ExtractionMethod.Ocr && page.OcrConfidence is { } confidence && confidence < threshold)
            .Select(page => page.OcrConfidence!.Value)
            .ToList();

        if (low.Count == 0)
        {
            return null;
        }

        var message = string.Create(
            CultureInfo.InvariantCulture,
            $"Some pages were read with OCR at low confidence (lowest {Math.Round(low.Min()):0} %). Check the original before relying on answers from these pages.");

        return message.Length <= OcrOptions.MaxWarningLength ? message : message[..OcrOptions.MaxWarningLength];
    }
}
