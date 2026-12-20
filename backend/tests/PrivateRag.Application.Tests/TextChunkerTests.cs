namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Chunks;

public sealed class TextChunkerTests
{
    private readonly TextChunker _chunker = new();

    private static ChunkingOptions Options(int target = 2000, int max = 2400, int min = 1000, int overlap = 200) =>
        new() { TargetSize = target, MaxSize = max, MinSize = min, OverlapSize = overlap };

    private const string Lease = """
        # Lease Agreement

        This lease is made between the landlord and the tenant for the premises at 12 Example Street.

        ## Clause 1. Term

        The lease runs for twelve months starting January 1 and renews automatically unless notice is given.

        ## Clause 12. Subletting

        ### 12.3 Subletting

        The tenant shall not sublet the premises or any part of it without the prior written consent of the landlord. Any breach of this clause is a material breach of the lease and entitles the landlord to terminate it.

        ## Clause 14. Late fees

        A late fee of fifty dollars applies if rent is not paid within five days of the due date.
        """;

    private static string Sentences(int count, string sentence = "The quick brown fox jumps over the lazy dog. ")
        => string.Concat(Enumerable.Repeat(sentence, count));

    // ------------------------------------------------------------------ basics

    [Theory]
    [InlineData("")]
    [InlineData("   \n\t\r\n  ")]
    public void Split_WhitespaceOrEmptyText_ReturnsNoChunks(string text)
    {
        Assert.Empty(_chunker.Split(text, Options()));
    }

    [Fact]
    public void Split_ShortTextWithoutHeadings_ReturnsSingleChunkWithNoPath()
    {
        var text = "The tenant shall not sublet the premises.";

        var chunk = Assert.Single(_chunker.Split(text, Options()));
        Assert.Equal((0, text.Length, text), (chunk.Start, chunk.End, chunk.Text));
        Assert.Null(chunk.SectionPath);
    }

    [Fact]
    public void Split_ShortLease_ReturnsSingleChunkWithDocumentPath()
    {
        var chunk = Assert.Single(_chunker.Split(Lease, Options()));
        Assert.Equal("Lease Agreement", chunk.SectionPath);
        Assert.StartsWith("# Lease Agreement", chunk.Text);
    }

    [Fact]
    public void Split_ChunksCarryTheSectionPathOfTheirFirstBlock()
    {
        // A 150-character target packs the lease into three chunks:
        // [title + intro + Clause 1 heading], [Clause 12 + 12.3 + text], [Clause 14 + text].
        var chunks = _chunker.Split(Lease, Options(target: 150, max: 300, min: 50, overlap: 20));

        Assert.Equal(3, chunks.Count);
        Assert.Equal("Lease Agreement", chunks[0].SectionPath);
        Assert.Equal("Lease Agreement › Clause 12. Subletting", chunks[1].SectionPath);
        Assert.StartsWith("## Clause 12. Subletting", chunks[1].Text);
        Assert.Equal("Lease Agreement › Clause 14. Late fees", chunks[2].SectionPath);
    }

    [Fact]
    public void Split_TokenCountIsEstimatedFromLength()
    {
        var text = Sentences(40);

        foreach (var chunk in _chunker.Split(text, Options(target: 500, max: 800, min: 100, overlap: 50)))
        {
            Assert.Equal((chunk.Length + 3) / 4, chunk.TokenCount);
        }
    }

    // ------------------------------------------------------------------ invariants

    [Fact]
    public void Split_OffsetsAreExactAndChunksMakeProgress()
    {
        var text = Lease + "\n\n" + Sentences(30) + "\n\n" + Lease;

        foreach (var options in new[] { Options(), Options(target: 300, max: 400, min: 100, overlap: 50), Options(overlap: 0) })
        {
            var chunks = _chunker.Split(text, options);
            Assert.NotEmpty(chunks);

            for (var i = 0; i < chunks.Count; i++)
            {
                Assert.Equal(i, chunks[i].Index);
                Assert.Equal(text[chunks[i].Start..chunks[i].End], chunks[i].Text);
                Assert.False(string.IsNullOrWhiteSpace(chunks[i].Text));

                if (i > 0)
                {
                    // A chunk either overlaps the previous one or starts after only whitespace
                    // (no overlap is added when the next chunk starts with a heading).
                    var gapIsWhiteSpace = chunks[i].Start <= chunks[i - 1].End
                        || text[chunks[i - 1].End..chunks[i].Start].All(char.IsWhiteSpace);
                    Assert.True(chunks[i].Start <= chunks[i - 1].End || gapIsWhiteSpace, "Chunks must be contiguous or overlap");
                    Assert.True(chunks[i].End > chunks[i - 1].End, "Every chunk must add new text");
                }
            }
        }
    }

    [Fact]
    public void Split_ChunksWithContent_NeverExceedMaxSize()
    {
        var text = Lease + "\n\n" + Sentences(40);

        var chunks = _chunker.Split(text, Options(target: 600, max: 800, min: 100, overlap: 60));

        // A chunk may exceed MaxSize only by the headings attached to its content.
        var headingChars = StructureParser.Parse(text)
            .Where(b => b.Kind == TextBlockKind.Heading)
            .Sum(b => b.End - b.Start);

        Assert.All(chunks, c => Assert.True(c.Length <= 800 + headingChars, $"Chunk length {c.Length}"));
    }

    [Fact]
    public void Split_OversizedParagraph_IsSplitAtSentenceEnds()
    {
        var text = Sentences(200);

        var chunks = _chunker.Split(text, Options(target: 500, max: 600, min: 100, overlap: 0));

        Assert.True(chunks.Count > 1);
        foreach (var chunk in chunks.Take(chunks.Count - 1))
        {
            Assert.EndsWith("dog.", chunk.Text.TrimEnd());
        }
    }

    [Fact]
    public void Split_WordLongerThanMax_IsSplitWithoutLosingCharacters()
    {
        var text = new string('x', 5000);

        var chunks = _chunker.Split(text, Options(target: 1000, max: 1200, min: 100, overlap: 0));

        Assert.All(chunks, c => Assert.True(c.Length <= 1200));
        Assert.Equal(5000, chunks.Max(c => c.End));
        Assert.Equal(string.Concat(chunks.Select(c => c.Text)), text);
    }

    // ------------------------------------------------------------------ overlap

    [Fact]
    public void Split_AdjacentChunks_OverlapAtSentenceBoundaries()
    {
        var text = Sentences(120);

        var chunks = _chunker.Split(text, Options(target: 800, max: 1000, min: 100, overlap: 200));

        Assert.True(chunks.Count > 2);
        for (var i = 1; i < chunks.Count; i++)
        {
            var overlap = chunks[i - 1].End - chunks[i].Start;
            Assert.InRange(overlap, 1, 200);
            Assert.StartsWith("The quick brown fox", chunks[i].Text);
            Assert.StartsWith("The quick brown fox", chunks[i - 1].Text[^overlap..]);
        }
    }

    [Fact]
    public void Split_NoOverlapWhenNextChunkStartsWithAHeading()
    {
        var text = "# First\n\n" + Sentences(20, "Alpha bravo charlie. ") + "\n\n# Second\n\n" + Sentences(5, "Delta echo foxtrot. ");

        var chunks = _chunker.Split(text, Options(target: 300, max: 500, min: 100, overlap: 100));

        var second = chunks.Single(c => c.Text.StartsWith("# Second"));
        Assert.StartsWith("# Second", second.Text);
        Assert.Equal("Second", second.SectionPath);
    }

    [Fact]
    public void Split_ZeroOverlap_ProducesAdjacentRanges()
    {
        var chunks = _chunker.Split(Sentences(50), Options(target: 400, max: 500, min: 100, overlap: 0));

        for (var i = 1; i < chunks.Count; i++)
        {
            Assert.True(chunks[i - 1].End <= chunks[i].Start);
        }
    }

    // ------------------------------------------------------------------ structure

    [Fact]
    public void Split_HeadingsAreNotLeftAloneAtTheEndOfAChunk()
    {
        var text = Sentences(10, "Alpha bravo. ") + "\n\n# Renewal\n\n## Notice\n\n" + Sentences(3, "Delta echo. ");

        var chunks = _chunker.Split(text, Options(target: 120, max: 160, min: 60, overlap: 0));

        foreach (var chunk in chunks.Take(chunks.Count - 1))
        {
            var lastLine = chunk.Text.TrimEnd().Split('\n')[^1].Trim();
            Assert.False(lastLine.StartsWith('#'), $"Chunk {chunk.Index} ends with heading '{lastLine}'");
        }
    }

    [Fact]
    public void Split_SmallTable_StaysInOneChunk()
    {
        var text = """
            # Fees

            | Item | Amount |
            |------|--------|
            | Rent | 1200   |
            | Late fee | 50 |

            Some closing text.
            """;

        var chunk = Assert.Single(_chunker.Split(text, Options()));
        Assert.Contains("| Late fee | 50 |", chunk.Text);
    }

    [Fact]
    public void Split_LargeTable_IsSplitBetweenRowsNeverInsideThem()
    {
        var rows = string.Join('\n', Enumerable.Range(0, 200).Select(i => $"| Item {i} | {i * 10} dollars |"));
        var text = "# Ledger\n\n| Item | Amount |\n|------|--------|\n" + rows;

        var chunks = _chunker.Split(text, Options(target: 800, max: 1000, min: 100, overlap: 0));

        Assert.True(chunks.Count > 3);
        Assert.All(chunks, chunk =>
        {
            var lines = chunk.Text.Split('\n').Where(l => l.Trim().Length > 0);
            foreach (var line in lines)
            {
                Assert.Matches(@"^(\||# |Item$)", line.Trim());
            }
        });
    }

    [Fact]
    public void Split_NumberedList_StaysTogetherWhenItFits()
    {
        var text = """
            Steps:

            - Sign the lease
            - Pay the deposit
            - Collect the keys
            """;

        var chunk = Assert.Single(_chunker.Split(text, Options()));
        Assert.Contains("- Collect the keys", chunk.Text);
    }

    [Fact]
    public void Split_TinyTrailingChunk_IsMergedIntoThePreviousOne()
    {
        // The paragraph splits at 600 characters into ~540 + ~450; the short tail alone
        // would be a chunk of 10 characters, so it is merged into the ~450 one.
        var text = Sentences(22) + "\n\nShort tail.";

        var chunks = _chunker.Split(text, Options(target: 300, max: 600, min: 100, overlap: 0));

        Assert.Equal(2, chunks.Count);
        Assert.EndsWith("Short tail.", chunks[^1].Text.TrimEnd());
        Assert.True(chunks[^1].Length >= 100);
        Assert.Equal(text[chunks[^1].Start..chunks[^1].End], chunks[^1].Text);
    }

    [Fact]
    public void Split_TinyTrailingChunk_IsNotMergedPastMaxSize()
    {
        // The paragraph is 585 characters and fills one chunk; merging the 10-character tail
        // would produce 597 > MaxSize, so the tail is kept as its own chunk.
        var text = Sentences(13) + "\n\nShort tail.";

        var chunks = _chunker.Split(text, Options(target: 400, max: 590, min: 200, overlap: 0));

        Assert.Equal(2, chunks.Count);
        Assert.Equal("Short tail.", chunks[^1].Text.Trim());
        Assert.All(chunks, c => Assert.True(c.Length <= 590, $"Chunk {c.Index} length {c.Length}"));
    }

    // ------------------------------------------------------------------ unicode

    [Fact]
    public void Split_EmojiAtEveryBoundaryPosition_NeverSplitsSurrogatePairs()
    {
        // Regression test: an emoji straddling a split used to produce an
        // unpaired surrogate that PostgreSQL rejected on insert (HTTP 500).
        for (var emojiIndex = 0; emojiIndex <= 400; emojiIndex++)
        {
            var text = new string('a', emojiIndex) + "\U0001F600" + new string('b', 400 - emojiIndex);
            var chunks = _chunker.Split(text, Options(target: 50, max: 60, min: 10, overlap: 10));

            foreach (var chunk in chunks)
            {
                Assert.True(IsWellFormedUtf16(chunk.Text), $"Broken chunk at emoji index {emojiIndex}");
                Assert.Equal(text[chunk.Start..chunk.End], chunk.Text);
            }

            Assert.Equal(text.Length, chunks.Max(c => c.End));
        }
    }

    [Fact]
    public void Split_EmojiInsideSentences_IsKeptWellFormed()
    {
        var text = string.Concat(Enumerable.Repeat("We love 🚀 launches and 🎉 parties. ", 100));

        var chunks = _chunker.Split(text, Options(target: 300, max: 400, min: 100, overlap: 50));

        Assert.All(chunks, c => Assert.True(IsWellFormedUtf16(c.Text)));
    }

    [Fact]
    public void Split_CrLfText_KeepsOffsetsIntoTheOriginalText()
    {
        var text = "# Title\r\n\r\n" + string.Join("\r\n\r\n", Enumerable.Repeat("Paragraph with some text.", 20)) + "\r\n";

        var chunks = _chunker.Split(text, Options(target: 100, max: 200, min: 40, overlap: 20));

        Assert.All(chunks, c => Assert.Equal(text[c.Start..c.End], c.Text));
    }

    // ------------------------------------------------------------------ options

    [Fact]
    public void Split_InvalidOptions_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => _chunker.Split("text", Options(target: 0)));
        Assert.Throws<InvalidOperationException>(() => _chunker.Split("text", Options(target: 100, max: 50)));
        Assert.Throws<InvalidOperationException>(() => _chunker.Split("text", Options(target: 100, min: 0)));
        Assert.Throws<InvalidOperationException>(() => _chunker.Split("text", Options(target: 100, min: 200)));
        Assert.Throws<InvalidOperationException>(() => _chunker.Split("text", Options(target: 100, overlap: 100)));
        Assert.Throws<InvalidOperationException>(() => _chunker.Split("text", Options(target: 100, overlap: -1)));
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
