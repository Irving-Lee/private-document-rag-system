namespace PrivateRag.Api.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

/// <summary>
/// Work items 5.1–5.2: <c>POST /api/search</c> and <c>GET /api/search/config</c>. No database is
/// touched: invalid input is rejected before any query runs (valid-input coverage is in the
/// integration tests, work item 7.1).
/// </summary>
public sealed class SearchEndpointTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static WebApplicationFactory<Program> Factory(bool embeddingEnabled = false) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting(
                "ConnectionStrings:DefaultConnection",
                "Host=localhost;Port=5432;Database=unused;Username=unused;Password=unused");
            builder.UseSetting("Embedding:Enabled", embeddingEnabled ? "true" : "false");
        });

    private static Task<HttpResponseMessage> PostAsync(WebApplicationFactory<Program> factory, object body)
    {
        var client = factory.CreateClient();
        return client.PostAsJsonAsync("/api/search", body, Json);
    }

    [Fact]
    public async Task Config_reports_keyword_only_search_when_embedding_is_disabled()
    {
        using var factory = Factory();

        var config = await factory.CreateClient().GetFromJsonAsync<JsonElement>("/api/search/config");

        Assert.False(config.GetProperty("semanticSearchEnabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, config.GetProperty("embeddingModel").ValueKind);
        Assert.Equal("english", config.GetProperty("keywordLanguage").GetString());
        Assert.Equal(10, config.GetProperty("defaultTop").GetInt32());
        Assert.Equal(50, config.GetProperty("maxTop").GetInt32());
        Assert.Equal(500, config.GetProperty("maxQueryLength").GetInt32());
        Assert.Equal(300, config.GetProperty("snippetLength").GetInt32());
    }

    [Fact]
    public async Task Config_reports_semantic_search_and_the_model_when_embedding_is_enabled()
    {
        using var factory = Factory(embeddingEnabled: true);

        var config = await factory.CreateClient().GetFromJsonAsync<JsonElement>("/api/search/config");

        Assert.True(config.GetProperty("semanticSearchEnabled").GetBoolean());
        Assert.Equal("bge-m3", config.GetProperty("embeddingModel").GetString());
    }

    [Theory]
    [InlineData("{}", "query is required")]
    [InlineData("""{"query":"   "}""", "query is required")]
    [InlineData("""{"query":"rent","top":0}""", "top must be between 1 and 50")]
    [InlineData("""{"query":"rent","top":51}""", "top must be between 1 and 50")]
    [InlineData("""{"query":"rent","docTypes":["spaceship"]}""", "Unknown document type 'spaceship'")]
    [InlineData("""{"query":"rent","documentDateFrom":"2024-02-01","documentDateTo":"2024-01-01"}""", "documentDateFrom must not be after documentDateTo")]
    public async Task Invalid_input_returns_400_problem_details(string json, string expectedDetail)
    {
        using var factory = Factory();
        using var response = await factory.CreateClient().PostAsync(
            "/api/search",
            new StringContent(json, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        Assert.Contains(expectedDetail, problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Malformed_json_returns_400_problem_details()
    {
        using var factory = Factory();
        using var response = await factory.CreateClient().PostAsync(
            "/api/search",
            new StringContent("{\"query\":", Encoding.UTF8, "application/json"));

        // Framework model binding answers with a ValidationProblemDetails; no stack trace leaks.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("One or more validation errors", body);
        Assert.DoesNotContain("   at ", body);
    }

    [Fact]
    public async Task Missing_body_returns_400()
    {
        using var factory = Factory();
        using var response = await factory.CreateClient().PostAsync(
            "/api/search",
            new StringContent(string.Empty, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Too_long_query_is_rejected_with_its_limit()
    {
        using var factory = Factory();

        using var response = await PostAsync(factory, new { query = new string('x', 501) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("at most 500 characters", problem.GetProperty("detail").GetString());
    }
}
