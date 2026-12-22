namespace PrivateRag.Infrastructure.TextExtraction;

/// <summary>
/// Writes rendered pages to a private temporary file so the OCR tool can read them, and deletes it
/// afterwards. Tesseract needs a real file; its name carries no document information.
/// </summary>
internal static class TemporaryImage
{
    private static readonly string Directory = Path.Combine(Path.GetTempPath(), "privaterag-ocr");

    public static string Write(byte[] png)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var path = Path.Combine(Directory, Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(path, png);
        return path;
    }

    public static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // A leftover file in the temp folder is harmless.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Raised when a document needs OCR on more pages than <c>Ocr:MaxPages</c> allows.</summary>
public sealed class OcrLimitException : Exception
{
    public OcrLimitException(int pagesNeedingOcr, int limit)
        : base($"This document needs OCR on {pagesNeedingOcr} pages; the limit is {limit} (Ocr:MaxPages).")
    {
        PagesNeedingOcr = pagesNeedingOcr;
        Limit = limit;
    }

    public int PagesNeedingOcr { get; }

    public int Limit { get; }
}
