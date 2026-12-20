namespace PrivateRag.Application.Chunks;

/// <summary>
/// A chunk produced by <see cref="ITextChunker"/>.
/// <see cref="Start"/> and <see cref="End"/> are UTF-16 code-unit offsets into
/// the source text and form a half-open range <c>[Start, End)</c>.
/// <see cref="Index"/> counts only non-whitespace chunks and starts at 0.
/// <see cref="SectionPath"/> is the heading path the chunk belongs to, for example
/// <c>Lease Agreement › Clause 12 › Subletting</c>, or null when the text has no headings.
/// </summary>
public sealed record TextChunk(int Index, int Start, int End, string Text, string? SectionPath = null, int TokenCount = 0)
{
    public int Length => End - Start;
}

public interface ITextChunker
{
    IReadOnlyList<TextChunk> Split(string text, ChunkingOptions options);
}
