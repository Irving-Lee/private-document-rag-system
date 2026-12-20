namespace PrivateRag.Application.Documents;

using PrivateRag.Application.Configuration;

public static class DocumentValidator
{
    public static string? Validate(string? fileName, long fileSizeBytes, DocumentStorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "A file is required.";
        }

        if (fileName.Length > DocumentStorageOptions.MaxFileNameLength)
        {
            return $"The file name is too long. Maximum length is {DocumentStorageOptions.MaxFileNameLength} characters.";
        }

        if (fileSizeBytes <= 0)
        {
            return "The uploaded file is empty.";
        }

        if (fileSizeBytes > options.MaxFileSizeBytes)
        {
            return $"The uploaded file is too large. Maximum allowed size is {FormatSize(options.MaxFileSizeBytes)}.";
        }

        var extension = Path.GetExtension(fileName);

        if (string.IsNullOrWhiteSpace(extension) ||
            !options.AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return $"Unsupported file type '{extension}'. Allowed types: {string.Join(", ", options.AllowedExtensions)}.";
        }

        return null;
    }

    public static string FormatSize(long bytes)
    {
        if (bytes >= 1024 * 1024)
        {
            return $"{bytes / (1024.0 * 1024.0):0.#} MB";
        }

        if (bytes >= 1024)
        {
            return $"{bytes / 1024.0:0.#} KB";
        }

        return $"{bytes} bytes";
    }
}
