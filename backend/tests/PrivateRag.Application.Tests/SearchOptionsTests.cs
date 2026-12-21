namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Search;

public sealed class SearchOptionsTests
{
    [Fact]
    public void Defaults_match_adr_0009()
    {
        var options = new SearchOptions();

        Assert.Equal(50, options.VectorCandidates);
        Assert.Equal(50, options.KeywordCandidates);
        Assert.Equal(60, options.RrfK);
        Assert.Equal(10, options.DefaultTop);
        Assert.Equal(50, options.MaxTop);
        Assert.Equal(300, options.SnippetLength);
        Assert.Equal("english", options.KeywordLanguage);
        options.Validate();
    }

    public static TheoryData<Action<SearchOptions>> InvalidSettings => new()
    {
        options => options.VectorCandidates = 0,
        options => options.KeywordCandidates = 1001,
        options => options.RrfK = 0,
        options => options.MaxTop = 201,
        options => options.DefaultTop = 51,
        options => options.MaxQueryLength = 0,
        options => options.SnippetLength = 10,
        options => options.KeywordLanguage = "german"
    };

    [Theory]
    [MemberData(nameof(InvalidSettings))]
    public void Invalid_settings_fail_at_startup(Action<SearchOptions> change)
    {
        var options = new SearchOptions();
        change(options);

        Assert.Throws<InvalidOperationException>(options.Validate);
    }
}
