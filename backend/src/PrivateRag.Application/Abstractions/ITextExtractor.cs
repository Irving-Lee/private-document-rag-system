namespace PrivateRag.Application.Abstractions;

using PrivateRag.Domain.Enums;

/// <summary>Text extracted from one page. Page numbers are 1-based.</summary>
public sealed record ExtractedPage(
    int PageNumber,
    string Text,
    ExtractionMethod Method,
    double? OcrConfidence = null);

/// <summary>Raised when a file cannot be read because it is encrypted/password-protected.</summary>
public sealed class EncryptedDocumentException : Exception
{
    public EncryptedDocumentException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

public interface ITextExtractor
{
    Task<IReadOnlyList<ExtractedPage>> ExtractAsync(
        string absoluteFilePath,
        string extension,
        CancellationToken cancellationToken = default);
}
