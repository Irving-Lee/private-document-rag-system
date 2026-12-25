namespace PrivateRag.Api.Tests;

using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Phase 13, ADR-0017 (Vault §8.1): a local API token protects every <c>/api</c> endpoint when
/// <c>Auth:ApiToken</c> is set; health checks, CORS preflight and Swagger stay open.
/// </summary>
public sealed class ApiTokenTests
{
    private const string Token = "test-token-0123456789abcdef";

    private static WebApplicationFactory<Program> Factory(string? token) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", "Host=localhost;Port=5432;Database=unused;Username=unused;Password=unused");
            builder.UseSetting("Auth:ApiToken", token ?? string.Empty);
        });

    private static async Task<HttpResponseMessage> GetDocumentsAsync(HttpClient client)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/documents");
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task Without_token_api_calls_are_rejected_with_401_problem_details()
    {
        using var factory = Factory(Token);
        var response = await GetDocumentsAsync(factory.CreateClient());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.Single().Scheme);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(401, body.GetProperty("status").GetInt32());
        Assert.Contains("API token is required", body.GetProperty("detail").GetString());
        Assert.DoesNotContain(Token, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Wrong_token_and_empty_bearer_are_rejected()
    {
        using var factory = Factory(Token);
        var client = factory.CreateClient();

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token + "x");
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetDocumentsAsync(client)).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer");
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetDocumentsAsync(client)).StatusCode);
    }

    [Fact]
    public async Task Correct_token_passes_the_gate_in_bearer_or_header_form()
    {
        using var factory = Factory(Token);

        // Past the middleware: the request reaches MVC, which fails on the dummy database (not 401).
        using var bearerClient = factory.CreateClient();
        bearerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "  " + Token + "  ");
        Assert.NotEqual(HttpStatusCode.Unauthorized, (await GetDocumentsAsync(bearerClient)).StatusCode);

        using var headerClient = factory.CreateClient();
        headerClient.DefaultRequestHeaders.Add("X-Api-Token", Token);
        Assert.NotEqual(HttpStatusCode.Unauthorized, (await GetDocumentsAsync(headerClient)).StatusCode);
    }

    [Fact]
    public async Task Health_checks_and_cors_preflight_stay_open()
    {
        using var factory = Factory(Token);
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);

        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/documents");
        preflight.Headers.Add("Origin", "http://localhost:3000");
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", "authorization");
        var response = await client.SendAsync(preflight);
        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Empty_token_disables_the_check()
    {
        using var factory = Factory(null);
        var response = await GetDocumentsAsync(factory.CreateClient());
        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public void Short_token_is_refused_at_startup()
    {
        using var factory = Factory("too-short");
        var exception = Assert.ThrowsAny<Exception>(() => factory.Services.GetService<Microsoft.Extensions.Options.IOptionsMonitor<Hosting.ApiTokenOptions>>());

        Assert.Contains("Auth:ApiToken must be at least 16 characters", exception.ToString());
    }

    [Theory]
    [InlineData("Authorization", "bearer abc")]
    [InlineData("X-Api-Token", " abc ")]
    [InlineData("Other", null)]
    public void Token_reader_accepts_bearer_and_header_forms(string header, string? value)
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        if (value is not null)
        {
            context.Request.Headers[header] = value;
        }

        Assert.Equal(header != "Other", Hosting.ApiTokenMiddleware.TryGetToken(context.Request, out var token));
        Assert.Equal(header == "Other" ? string.Empty : "abc", token);
    }
}
