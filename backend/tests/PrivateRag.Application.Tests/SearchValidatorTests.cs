namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Search;

/// <summary>Work item 4.1: request validation and filter normalization.</summary>
public sealed class SearchValidatorTests
{
    private readonly SearchOptions _options = new();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Query_is_required(string? query)
    {
        var error = Assert.Throws<SearchValidationException>(() => SearchValidator.Validate(new SearchRequest(query), _options));
        Assert.Contains("query is required", error.Message);
    }

    [Fact]
    public void Null_request_is_rejected()
    {
        Assert.Throws<SearchValidationException>(() => SearchValidator.Validate(null, _options));
    }

    [Fact]
    public void Query_is_trimmed_and_length_is_bounded()
    {
        Assert.Equal("rent", SearchValidator.Validate(new SearchRequest("  rent "), _options).Query);

        var longQuery = new string('a', _options.MaxQueryLength + 1);
        var error = Assert.Throws<SearchValidationException>(() => SearchValidator.Validate(new SearchRequest(longQuery), _options));
        Assert.Contains("at most 500 characters", error.Message);
    }

    [Fact]
    public void Top_defaults_and_is_bounded()
    {
        Assert.Equal(_options.DefaultTop, SearchValidator.Validate(new SearchRequest("rent"), _options).Top);
        Assert.Equal(7, SearchValidator.Validate(new SearchRequest("rent", Top: 7), _options).Top);

        foreach (var top in new[] { 0, -1, 51 })
        {
            var error = Assert.Throws<SearchValidationException>(() => SearchValidator.Validate(new SearchRequest("rent", top), _options));
            Assert.Contains("top must be between 1 and 50", error.Message);
        }
    }

    [Fact]
    public void Document_types_are_canonicalized_case_insensitively_and_deduplicated()
    {
        var search = SearchValidator.Validate(new SearchRequest("rent", DocTypes: ["lease", " Lease ", "", "tax"]), _options);

        Assert.Equal(["Lease", "Tax"], search.Filters.DocTypes);
    }

    [Fact]
    public void Unknown_document_type_is_rejected_and_lists_the_allowed_ones()
    {
        var error = Assert.Throws<SearchValidationException>(
            () => SearchValidator.Validate(new SearchRequest("rent", DocTypes: ["spaceship"]), _options));

        Assert.Contains("Unknown document type 'spaceship'", error.Message);
        Assert.Contains("Lease", error.Message);
        Assert.Contains("Manual", error.Message);
    }

    [Fact]
    public void Numeric_document_type_names_are_rejected()
    {
        // Enum.TryParse accepts numbers; "99" is not a defined type and must not reach the query.
        Assert.Throws<SearchValidationException>(
            () => SearchValidator.Validate(new SearchRequest("rent", DocTypes: ["99"]), _options));
    }

    [Fact]
    public void Tags_are_trimmed_and_deduplicated()
    {
        var search = SearchValidator.Validate(new SearchRequest("rent", Tags: [" housing ", "Housing", "", "flat 2"]), _options);

        Assert.Equal(["housing", "flat 2"], search.Filters.Tags);
    }

    [Fact]
    public void Too_many_or_too_long_tags_are_rejected()
    {
        var tooMany = Enumerable.Range(0, 21).Select(i => $"tag{i}").ToList();
        Assert.Contains("At most 20 tags", Assert.Throws<SearchValidationException>(
            () => SearchValidator.Validate(new SearchRequest("rent", Tags: tooMany), _options)).Message);

        Assert.Contains("64 characters", Assert.Throws<SearchValidationException>(
            () => SearchValidator.Validate(new SearchRequest("rent", Tags: [new string('x', 65)]), _options)).Message);
    }

    [Fact]
    public void Inverted_date_range_is_rejected()
    {
        var error = Assert.Throws<SearchValidationException>(() => SearchValidator.Validate(
            new SearchRequest("rent", DocumentDateFrom: new DateOnly(2024, 2, 1), DocumentDateTo: new DateOnly(2024, 1, 1)),
            _options));

        Assert.Contains("documentDateFrom must not be after documentDateTo", error.Message);
    }

    [Fact]
    public void Same_day_range_is_allowed()
    {
        var day = new DateOnly(2024, 1, 31);
        var search = SearchValidator.Validate(new SearchRequest("rent", DocumentDateFrom: day, DocumentDateTo: day), _options);

        Assert.Equal(day, search.Filters.DocumentDateFrom);
        Assert.Equal(day, search.Filters.DocumentDateTo);
    }

    [Fact]
    public void All_problems_are_reported_together()
    {
        var error = Assert.Throws<SearchValidationException>(
            () => SearchValidator.Validate(new SearchRequest(" ", Top: 999, DocTypes: ["nope"]), _options));

        Assert.Contains("query is required", error.Message);
        Assert.Contains("top must be between", error.Message);
        Assert.Contains("Unknown document type", error.Message);
    }
}
