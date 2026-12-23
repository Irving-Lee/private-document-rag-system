namespace PrivateRag.Application.Configuration;

/// <summary>Bound from the "DocumentStorage" configuration section.</summary>
public sealed class DocumentStorageOptions
{
    public const string SectionName = "DocumentStorage";

    public const int MaxFileNameLength = 255;

    public const int MaxTagCount = 20;

    public const int MaxTagLength = 64;

    // Image files are OCR documents; without OCR they fail with a clear message.
    private static readonly string[] DefaultExtensions = [".txt", ".md", ".pdf", ".docx", ".png", ".jpg", ".jpeg"];

    private string[] _allowedExtensions = DefaultExtensions;

    public string BasePath { get; set; } = "storage/documents";

    public long MaxFileSizeBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>
    /// Allowed upload extensions. The setter normalizes to lower case and removes duplicates because
    /// the .NET configuration binder appends to pre-populated collections instead of replacing them.
    /// </summary>
    public string[] AllowedExtensions
    {
        get => _allowedExtensions;
        set => _allowedExtensions = value is { Length: > 0 }
            ? value.Select(extension => extension.ToLowerInvariant()).Distinct().ToArray()
            : DefaultExtensions;
    }
}
