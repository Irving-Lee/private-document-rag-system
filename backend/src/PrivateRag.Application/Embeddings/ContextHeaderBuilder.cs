namespace PrivateRag.Application.Embeddings;

/// <summary>
/// Builds the "Title › Section path" header that is embedded together with each chunk
/// (ADR-0008, D2). The title comes from the file name and document type; the section path
/// from the chunker. When the document has its own title heading, the section path already
/// starts with it and is used as-is.
/// </summary>
public static class ContextHeaderBuilder
{
    public const string Separator = " › ";

    public const int MaxLength = 1024;

    public static string Build(string documentTitle, string? sectionPath)
    {
        var title = Collapse(documentTitle);
        var path = Collapse(sectionPath ?? string.Empty);

        string header;
        if (path.Length == 0)
        {
            header = title;
        }
        else if (title.Length == 0 || path == title || path.StartsWith(title + Separator, StringComparison.Ordinal))
        {
            header = path;
        }
        else
        {
            header = title + Separator + path;
        }

        return header.Length <= MaxLength ? header : header[..SnapBeforeSurrogate(header, MaxLength)].TrimEnd();
    }

    /// <summary>File name without extension, plus the document type unless it is <c>Other</c>.</summary>
    public static string BuildDocumentTitle(string originalFileName, string docType)
    {
        ArgumentNullException.ThrowIfNull(originalFileName);
        var name = Path.GetFileNameWithoutExtension(originalFileName).Trim();
        if (name.Length == 0)
        {
            name = "Untitled";
        }

        return string.IsNullOrWhiteSpace(docType) || string.Equals(docType, "Other", StringComparison.OrdinalIgnoreCase)
            ? name
            : name + " (" + docType.Trim() + ")";
    }

    private static string Collapse(string value)
    {
        var builder = new System.Text.StringBuilder(value.Length);
        var previousWasSpace = false;
        foreach (var c in value)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!previousWasSpace && builder.Length > 0)
                {
                    builder.Append(' ');
                }

                previousWasSpace = true;
                continue;
            }

            builder.Append(c);
            previousWasSpace = false;
        }

        return builder.ToString().TrimEnd();
    }

    private static int SnapBeforeSurrogate(string text, int end)
        => end > 0 && char.IsHighSurrogate(text[end - 1]) ? end - 1 : end;
}
