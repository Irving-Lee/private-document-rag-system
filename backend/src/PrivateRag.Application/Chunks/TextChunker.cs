namespace PrivateRag.Application.Chunks;

/// <summary>
/// Fixed-size, character-window chunker with overlap.
/// Windows never split a UTF-16 surrogate pair, so every chunk is valid
/// Unicode text that can be stored as UTF-8. Whitespace-only windows are
/// skipped and do not consume a chunk index.
/// </summary>
public sealed class TextChunker : ITextChunker
{
    public IReadOnlyList<TextChunk> Split(string text, ChunkingOptions options)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var step = options.ChunkSize - options.ChunkOverlap;
        var chunks = new List<TextChunk>();
        var start = 0;

        while (start < text.Length)
        {
            var end = Math.Min(start + options.ChunkSize, text.Length);
            end = SnapEndBeforeSurrogatePair(text, end);

            if (!IsWhiteSpace(text.AsSpan(start, end - start)))
            {
                chunks.Add(new TextChunk(chunks.Count, start, end, text[start..end]));
            }

            if (end >= text.Length)
            {
                break;
            }

            start = SnapStartBeforeSurrogatePair(text, start + step);
        }

        return chunks;
    }

    /// <summary>Moves an exclusive end one position left if it splits a surrogate pair.</summary>
    private static int SnapEndBeforeSurrogatePair(string text, int end)
    {
        if (end > 0 && end < text.Length && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]))
        {
            return end - 1;
        }

        return end;
    }

    /// <summary>Moves a start one position right if it would begin inside a surrogate pair.</summary>
    private static int SnapStartBeforeSurrogatePair(string text, int start)
    {
        if (start > 0 && start < text.Length && char.IsLowSurrogate(text[start]) && char.IsHighSurrogate(text[start - 1]))
        {
            return start + 1;
        }

        return start;
    }

    private static bool IsWhiteSpace(ReadOnlySpan<char> span)
    {
        foreach (var character in span)
        {
            if (!char.IsWhiteSpace(character))
            {
                return false;
            }
        }

        return true;
    }
}
