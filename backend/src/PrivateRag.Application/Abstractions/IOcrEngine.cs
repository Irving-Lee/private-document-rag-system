namespace PrivateRag.Application.Abstractions;

/// <summary>
/// One recognised word with its bounding box in image pixels (origin top-left) and
/// Tesseract's confidence (0–100). Used for table detection.
/// </summary>
public sealed record OcrWord(double Left, double Top, double Width, double Height, double Confidence, string Text)
{
    public double Right => Left + Width;

    public double Bottom => Top + Height;
}

/// <summary>OCR output for one image. <see cref="Confidence"/> is the mean word confidence (0–100), or null when no words were found.</summary>
public sealed record OcrResult(string Text, IReadOnlyList<OcrWord> Words, double? Confidence);

/// <summary>Whether the OCR tool can be started; <see cref="Version"/> is its version line.</summary>
public sealed record OcrEngineInfo(bool Available, string? Version, string? Message);

/// <summary>Reads text and word positions from an image file with a local OCR engine.</summary>
public interface IOcrEngine
{
    /// <summary>
    /// Recognises one image. Throws <see cref="OcrUnavailableException"/> when the tool cannot be started
    /// and <see cref="OcrTimeoutException"/> when it does not finish in time.
    /// </summary>
    Task<OcrResult> ReadAsync(string absoluteImagePath, CancellationToken cancellationToken = default);

    /// <summary>Runs the tool's version command. Never throws for a missing tool.</summary>
    Task<OcrEngineInfo> CheckAsync(CancellationToken cancellationToken = default);
}

/// <summary>Raised when the OCR tool is not installed or cannot be started.</summary>
public sealed class OcrUnavailableException : Exception
{
    public OcrUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

/// <summary>Raised when the OCR tool does not finish within the configured time.</summary>
public sealed class OcrTimeoutException : Exception
{
    public OcrTimeoutException(string message)
        : base(message)
    {
    }
}
