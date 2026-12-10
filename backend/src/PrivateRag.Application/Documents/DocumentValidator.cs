using PrivateRag.Application.Configuration;

namespace PrivateRag.Application.Documents;

public static class DocumentValidator
{
    public static string? Validate(string? fileName, long fileSizeBytes, DocumentStorageOptions options)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "A file is required.";
        }

        if (fileSizeBytes <= 0)
        {
            return "The uploaded file is empty.";
        }

        if (fileSizeBytes > options.MaxFileSizeBytes)
        {
            return $"The uploaded file is too large. Maximum allowed size is {options.MaxFileSizeBytes} bytes (10 MB).";
        }

        var extension = Path.GetExtension(fileName);

        if (string.IsNullOrWhiteSpace(extension) ||
            !options.AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return $"Unsupported file type '{extension}'. Allowed types: {string.Join(", ", options.AllowedExtensions)}.";
        }

        return null;
    }
}
