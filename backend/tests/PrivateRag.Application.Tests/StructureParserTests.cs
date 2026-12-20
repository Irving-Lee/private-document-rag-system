namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Chunks;

public sealed class StructureParserTests
{
    private static IReadOnlyList<TextBlock> Parse(string text) => StructureParser.Parse(text);

    private static TextBlock[] Of(string text, TextBlockKind kind) => Parse(text).Where(b => b.Kind == kind).ToArray();

    private static string[] Headings(string text) =>
        Of(text, TextBlockKind.Heading).Select(b => text[b.Start..b.End]).ToArray();

    [Fact]
    public void MarkdownHeadings_BuildNestedPaths()
    {
        var text = """
            # Lease Agreement

            This lease is made between landlord and tenant.

            ## Clause 12

            ### Subletting

            The tenant shall not sublet the premises.
            """;

        var blocks = Parse(text);
        var paragraph = blocks.Last();
        Assert.Equal(TextBlockKind.Paragraph, paragraph.Kind);
        Assert.Equal("Lease Agreement › Clause 12 › Subletting", paragraph.SectionPath);

        Assert.Equal(["# Lease Agreement", "## Clause 12", "### Subletting"], Headings(text));
    }

    [Fact]
    public void SiblingHeading_PopsDeeperLevels()
    {
        var text = """
            # A

            ## B

            text under b

            # C

            text under c
            """;

        var paragraphs = Of(text, TextBlockKind.Paragraph);
        Assert.Equal(["A › B", "C"], paragraphs.Select(p => p.SectionPath));
    }

    [Fact]
    public void UnderlinedHeadings_AreDetected()
    {
        var text = """
            LEASE AGREEMENT
            ===============

            Renewal
            -------

            The lease renews yearly.
            """;

        var blocks = Parse(text);
        var headings = blocks.Where(b => b.Kind == TextBlockKind.Heading).ToArray();
        Assert.Equal(2, headings.Length);
        Assert.Equal(1, headings[0].Level);
        Assert.Equal(2, headings[1].Level);
        Assert.Equal("LEASE AGREEMENT › Renewal", blocks.Last().SectionPath);
    }

    [Theory]
    [InlineData("Section 7 Renewal", 1, "Section 7 Renewal")]
    [InlineData("Section 7.2. Exceptions", 2, "Section 7.2 Exceptions")]
    [InlineData("ARTICLE IV – TERM", 1, "ARTICLE IV – TERM")]
    [InlineData("Clause 3: Payment", 1, "Clause 3 Payment")]
    public void KeywordHeadings_AreDetected(string line, int level, string title)
    {
        var block = Assert.Single(Parse(line), b => b.Kind == TextBlockKind.Heading);
        Assert.Equal(level, block.Level);
        Assert.Equal(title, block.SectionPath);
    }

    [Theory]
    [InlineData("12.3 Subletting", 2, "12.3 Subletting")]
    [InlineData("12.3. The tenant shall not sublet.", 2, "12.3 The tenant shall not sublet")]
    [InlineData("12 Subletting", 1, "12 Subletting")]
    [InlineData("12.3.1 Notice required", 3, "12.3.1 Notice required")]
    public void NumberedClauses_AreDetected(string line, int level, string title)
    {
        var block = Assert.Single(Parse(line), b => b.Kind == TextBlockKind.Heading);
        Assert.Equal(level, block.Level);
        Assert.Equal(title, block.SectionPath);
    }

    [Theory]
    [InlineData("2024 was a busy year.")]
    [InlineData("3 cats were seen in the garden.")]
    [InlineData("3 Cats were seen in the garden.")]
    [InlineData("This paragraph starts with words.")]
    public void SentenceLikeLines_AreParagraphs(string line)
    {
        Assert.DoesNotContain(Parse(line), b => b.Kind == TextBlockKind.Heading);
    }

    [Fact]
    public void AllCapsLine_IsHeading_ButMixedCaseIsNot()
    {
        Assert.Single(Of("TERM AND RENT", TextBlockKind.Heading));
        Assert.Empty(Of("Notice to all tenants", TextBlockKind.Heading));
        Assert.Empty(Of("IMPORTANT: please read this sentence carefully, it is long.", TextBlockKind.Heading));
    }

    [Theory]
    [InlineData("- Renewal notice must be given")]
    [InlineData("* Renewal notice")]
    [InlineData("• Renewal notice")]
    [InlineData("1. Pay rent on the first")]
    [InlineData("(a) Late fees apply")]
    [InlineData("(iv) Inspection rights")]
    [InlineData("iv. Inspection rights")]
    public void ListItems_AreNotHeadings(string line)
    {
        var block = Assert.Single(Parse(line));
        Assert.Equal(TextBlockKind.ListItem, block.Kind);
    }

    [Fact]
    public void TableRows_FormOneTableBlock()
    {
        var text = """
            | Item | Amount |
            |------|--------|
            | Rent | 1200   |
            | Late fee | 50 |

            After the table.
            """;

        var table = Assert.Single(Of(text, TextBlockKind.Table));
        Assert.Contains("| Rent | 1200   |", text[table.Start..table.End]);
        Assert.Single(Of(text, TextBlockKind.Paragraph));
    }

    [Fact]
    public void Blocks_AreOrderedAndCoverAllNonWhitespaceContent()
    {
        var text = """
            LEASE AGREEMENT

            ## 1. Term

            One year starting January 1.

            ## 2. Rent

            | Month | Rent |
            |-------|------|
            | Jan   | 1000 |

            - Rent is due monthly
            - Late fee applies

            ALL RIGHTS RESERVED
            """;

        var blocks = Parse(text);
        var covered = new bool[text.Length];
        var lastEnd = -1;

        foreach (var block in blocks)
        {
            Assert.True(block.Start >= lastEnd, "Blocks must not overlap");
            lastEnd = block.End;
            for (var i = block.Start; i < block.End; i++)
            {
                covered[i] = true;
            }
        }

        for (var i = 0; i < text.Length; i++)
        {
            if (!char.IsWhiteSpace(text[i]))
            {
                Assert.True(covered[i], $"Character {i} ('{text[i]}') is not covered");
            }
        }
    }

    [Fact]
    public void LongSectionPaths_AreCappedAndKeepTheDeepestLevels()
    {
        var builder = new System.Text.StringBuilder();
        for (var i = 0; i < 20; i++)
        {
            builder.Append(new string('a', i + 1)).Append('\n').Append('\n').Append(new string('#', (i % 6) + 1)).Append(' ').AppendLine(new string('b', 50)).Append('\n');
        }

        var blocks = StructureParser.Parse(builder.ToString(), maxSectionPathLength: 200);
        Assert.All(blocks, block => Assert.True(block.SectionPath.Length <= 200, $"Path too long: {block.SectionPath.Length}"));
    }

    [Fact]
    public void CrLfLineEndings_AreHandled()
    {
        var text = "# Title\r\n\r\nBody text.\r\n";

        var blocks = Parse(text);
        Assert.Single(blocks, b => b.Kind == TextBlockKind.Heading);
        Assert.Equal("Title", blocks.Last().SectionPath);
    }
}
