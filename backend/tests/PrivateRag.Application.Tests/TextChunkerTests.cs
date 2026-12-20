namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Chunks;

public sealed class TextChunkerTests
{
    private readonly TextChunker _chunker = new();

    private static ChunkingOptions Options(int size = 1000, int overlap = 200) =>
        new() { ChunkSize = size, ChunkOverlap = overlap };

    [Theory]
    [InlineData("")]
    [InlineData("   \n\t\r\n  ")]
    public void Split_WhitespaceOrEmptyText_ReturnsNoChunks(string text)
    {
        Assert.Empty(_chunker.Split(text, Options()));
    }

    [Fact]
    public void Split_ShortText_ReturnsSingleChunkCoveringWholeText()
    {
        var text = "The tenant shall not sublet the premises.";

        var chunks = _chunker.Split(text, Options());

        var chunk = Assert.Single(chunks);
        Assert.Equal(0, chunk.Index);
        Assert.Equal(0, chunk.Start);
        Assert.Equal(text.Length, chunk.End);
        Assert.Equal(text, chunk.Text);
    }

    [Fact]
    public void Split_TextExactlyOneChunkSize_ReturnsSingleChunk()
    {
        var text = new string('a', 1000);

        var chunks = _chunker.Split(text, Options());

        Assert.Single(chunks);
        Assert.Equal(1000, chunks[0].Length);
    }

    [Fact]
    public void Split_TextOf2025Characters_ProducesDocumentedOverlapLayout()
    {
        var text = string.Concat(Enumerable.Repeat("The quick brown fox jumps over the lazy dog. ", 45));

        var chunks = _chunker.Split(text, Options());

        Assert.Equal(3, chunks.Count);
        Assert.Equal((0, 1000), (chunks[0].Start, chunks[0].End));
        Assert.Equal((800, 1800), (chunks[1].Start, chunks[1].End));
        Assert.Equal((1600, text.Length), (chunks[2].Start, chunks[2].End));
    }

    [Fact]
    public void Split_AdjacentChunks_OverlapByConfiguredAmount()
    {
        var text = string.Concat(Enumerable.Repeat("abcdefghij", 500));

        var chunks = _chunker.Split(text, Options(size: 100, overlap: 20));

        for (var i = 1; i < chunks.Count; i++)
        {
            Assert.Equal(20, chunks[i - 1].End - chunks[i].Start);
            Assert.Equal(80, chunks[i].Start - chunks[i - 1].Start);
        }

        // Every chunk's text matches its recorded offsets.
        foreach (var chunk in chunks)
        {
            Assert.Equal(text[chunk.Start..chunk.End], chunk.Text);
        }
    }

    [Fact]
    public void Split_WhitespaceOnlyWindow_IsSkippedWithoutConsumingAnIndex()
    {
        var text = new string('a', 100) + new string(' ', 100) + new string('b', 100);

        var chunks = _chunker.Split(text, Options(size: 100, overlap: 0));

        Assert.Equal(["a", "b"], chunks.Select(c => c.Text[..1]));
        Assert.Equal([0, 1], chunks.Select(c => c.Index));
    }

    [Fact]
    public void Split_EmojiAtEveryBoundaryPosition_NeverSplitsSurrogatePairs()
    {
        // Regression test: an emoji straddling the window end used to produce an
        // unpaired surrogate that PostgreSQL rejected on insert (HTTP 500).
        for (var emojiIndex = 0; emojiIndex <= 400; emojiIndex++)
        {
            var text = new string('a', emojiIndex) + "\U0001F600" + new string('b', 400 - emojiIndex);
            var chunks = _chunker.Split(text, Options(size: 50, overlap: 10));

            foreach (var chunk in chunks)
            {
                Assert.True(IsWellFormedUtf16(chunk.Text), $"Broken chunk at emoji index {emojiIndex}");
                Assert.Equal(text[chunk.Start..chunk.End], chunk.Text);
            }

            // No character is lost: the joined covered ranges reach the end.
            Assert.Equal(text.Length, chunks.Max(c => c.End));
        }
    }

    [Fact]
    public void Split_InvalidOptions_Throws()
    {
        var chunker = new TextChunker();

        Assert.Throws<InvalidOperationException>(() => chunker.Split("text", Options(size: 0)));
        Assert.Throws<InvalidOperationException>(() => chunker.Split("text", Options(size: 10, overlap: 10)));
        Assert.Throws<InvalidOperationException>(() => chunker.Split("text", Options(size: 10, overlap: -1)));
    }

    private static bool IsWellFormedUtf16(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (char.IsHighSurrogate(value[i]))
            {
                if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]))
                {
                    return false;
                }

                i++;
            }
            else if (char.IsLowSurrogate(value[i]))
            {
                return false;
            }
        }

        return true;
    }
}
