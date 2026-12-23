namespace PrivateRag.Application.Ocr;

using System.Globalization;
using System.Text;
using PrivateRag.Domain.Entities;

/// <summary>
/// Removes invisible Unicode format characters from extracted text before it is stored or
/// embedded: zero-width characters, bidirectional overrides/isolates (which can make text
/// read differently from how it renders, the "Trojan Source" trick), the byte-order mark,
/// soft hyphens, and other <see cref="UnicodeCategory.Format"/> characters. Tab, line feed
/// and carriage return are kept so the layout survives. Text hidden this way can otherwise
/// smuggle instructions into the answer prompt.
/// </summary>
public static class HiddenText
{
    /// <summary>Returns the text without hidden format characters and how many were removed.</summary>
    public static (string Text, int Removed) Strip(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return (text ?? string.Empty, 0);
        }

        StringBuilder? builder = null;
        var removed = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (IsHidden(ch))
            {
                if (builder is null)
                {
                    builder = new StringBuilder(text.Length);
                    builder.Append(text, 0, i);
                }

                removed++;
                continue;
            }

            builder?.Append(ch);
        }

        return builder is null ? (text, 0) : (builder.ToString(), removed);
    }

    /// <summary>The user-facing warning for a removed count, capped at <see cref="Document.MaxWarningLength"/>.</summary>
    public static string BuildWarning(int removed)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(removed);

        return Cap(string.Create(
            CultureInfo.InvariantCulture,
            $"Hidden formatting characters were removed ({removed}). Text copied from other tools can carry invisible characters, so check the original if the text looks incomplete."));
    }

    /// <summary>Joins the OCR and hidden-text warnings with a space and caps the result at the stored length.</summary>
    public static string? Combine(params string?[] warnings)
    {
        var parts = warnings.Where(w => !string.IsNullOrWhiteSpace(w)).ToList();
        if (parts.Count == 0)
        {
            return null;
        }

        return Cap(string.Join(' ', parts));
    }

    private static string Cap(string message) =>
        message.Length <= Document.MaxWarningLength ? message : message[..Document.MaxWarningLength];

    private static bool IsHidden(char ch) =>
        ch != '\t' && ch != '\n' && ch != '\r'
        && CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.Format;
}
