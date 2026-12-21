namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Search;

/// <summary>Work item 4.5: plain-text snippets around the first keyword hit.</summary>
public sealed class SnippetBuilderTests
{
    private static string Filler(int words) => string.Join(' ', Enumerable.Repeat("lorem ipsum dolor sit amet", words));

    [Fact]
    public void Short_text_is_collapsed_and_returned_whole()
    {
        Assert.Equal("Rent is due on the first.", SnippetBuilder.Build("  Rent   is\n\tdue on the first. ", "rent", 300));
    }

    [Fact]
    public void Long_text_starts_near_the_first_term()
    {
        var text = Filler(40) + " The tenant may not sublet without consent. " + Filler(40);

        var snippet = SnippetBuilder.Build(text, "subletting sublet", 120);

        Assert.Contains("sublet", snippet);
        Assert.StartsWith("…", snippet);
        Assert.EndsWith("…", snippet);
        Assert.True(snippet.Length <= 122, snippet);
    }

    [Fact]
    public void Term_at_the_start_has_no_leading_ellipsis()
    {
        var snippet = SnippetBuilder.Build("Deposit is 500 euro. " + Filler(60), "deposit", 80);

        Assert.StartsWith("Deposit", snippet);
        Assert.EndsWith("…", snippet);
    }

    [Fact]
    public void Without_a_matching_term_the_snippet_starts_at_the_beginning()
    {
        var snippet = SnippetBuilder.Build("Parking is not included. " + Filler(60), "garage", 80);

        Assert.StartsWith("Parking", snippet);
    }

    [Fact]
    public void Matching_is_case_insensitive()
    {
        var snippet = SnippetBuilder.Build(Filler(40) + " Monthly RENT review " + Filler(40), "rent", 100);

        Assert.Contains("RENT", snippet);
        Assert.StartsWith("…", snippet);
    }

    [Fact]
    public void Whole_words_only_so_repay_does_not_match_pay()
    {
        var text = "We repay quickly. " + Filler(30) + " You pay rent on day one. " + Filler(30);

        var snippet = SnippetBuilder.Build(text, "pay", 60);

        Assert.Contains("pay rent", snippet);
        Assert.DoesNotContain("repay", snippet);
    }

    [Fact]
    public void Punctuated_terms_stay_whole()
    {
        var text = Filler(30) + " Clause 12.3 applies to 1,450 euro. " + Filler(30);

        Assert.Contains("12.3", SnippetBuilder.Build(text, "12.3", 80));
        Assert.Contains("1,450", SnippetBuilder.Build(text, "1,450", 80));
    }

    [Fact]
    public void Extract_terms_drops_quotes_operators_and_single_characters()
    {
        var terms = SnippetBuilder.ExtractTerms("\"lease agreement\" OR sublet -parking a");

        Assert.Equal(["lease", "agreement", "sublet", "parking"], terms);
        Assert.Empty(SnippetBuilder.ExtractTerms(null));
        Assert.Empty(SnippetBuilder.ExtractTerms("   "));
    }

    [Fact]
    public void Empty_text_gives_empty_snippet()
    {
        Assert.Equal(string.Empty, SnippetBuilder.Build(string.Empty, "rent", 300));
    }
}
