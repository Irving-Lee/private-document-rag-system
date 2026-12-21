namespace PrivateRag.Application.Embeddings;

using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Builds the exact text that is sent to the embedding model: the context header, a blank
/// line, then the chunk text (ADR-0008, D2). The hash of this text lets reindexing reuse a
/// stored vector when the input did not change.
/// </summary>
public static class EmbeddedText
{
    public const string Separator = "\n\n";

    public static string Compose(string? contextHeader, string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return string.IsNullOrWhiteSpace(contextHeader) ? text : contextHeader + Separator + text;
    }

    /// <summary>Lower-case hex SHA-256 of <see cref="Compose"/> for the same inputs.</summary>
    public static string Hash(string? contextHeader, string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Compose(contextHeader, text))));
}
