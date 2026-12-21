namespace PrivateRag.Infrastructure.Tests;

using System.Net;
using PrivateRag.Application.Embeddings;
using PrivateRag.Infrastructure.Embeddings;

/// <summary>Provider probes for the status card (work item 6.3): never throw, never send text or keys in URLs.</summary>
public sealed class EmbeddingHealthCheckTests
{
    [Fact]
    public async Task Ollama_Health_IsTrueOn200AndUsesTheTagsEndpoint()
    {
        var handler = new RecordingHandler((_, _, _, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, """{"models":[]}""")));
        var model = new OllamaEmbeddingModel(Ollama(), handler.CreateClient());

        Assert.True(await model.CheckHealthAsync());
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("http://localhost:11434/api/tags", request.Uri.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Ollama_Health_IsFalseForErrorStatus(HttpStatusCode status)
    {
        var handler = new RecordingHandler((_, _, _, _) => Task.FromResult(RecordingHandler.Json(status, "{}")));
        var model = new OllamaEmbeddingModel(Ollama(), handler.CreateClient());

        Assert.False(await model.CheckHealthAsync());
    }

    [Fact]
    public async Task Ollama_Health_IsFalseWhenUnreachable()
    {
        var handler = new RecordingHandler((_, _, _, _) => throw new HttpRequestException("connection refused"));
        var model = new OllamaEmbeddingModel(Ollama(), handler.CreateClient());

        Assert.False(await model.CheckHealthAsync());
    }

    [Fact]
    public async Task Gemini_Health_SendsKeyInHeaderOnly()
    {
        var handler = new RecordingHandler((_, _, _, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, """{"name":"models/gemini-embedding-001"}""")));
        var model = new GeminiEmbeddingModel(Gemini(), handler.CreateClient());

        Assert.True(await model.CheckHealthAsync());
        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-embedding-001", request.Uri.ToString());
        Assert.DoesNotContain("key", request.Uri.Query, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["secret-key"], request.Headers["x-goog-api-key"]);
    }

    [Fact]
    public async Task CallerCancellation_Propagates()
    {
        var handler = new RecordingHandler(async (_, _, _, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return RecordingHandler.Json(HttpStatusCode.OK, "{}");
        });
        var model = new OllamaEmbeddingModel(Ollama(), handler.CreateClient());
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(50);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.CheckHealthAsync(cts.Token));
    }

    private static EmbeddingOptions Ollama() => new() { Enabled = true, Provider = EmbeddingOptions.OllamaProvider, Model = "bge-m3" };

    private static EmbeddingOptions Gemini() => new() { Enabled = true, Provider = EmbeddingOptions.GeminiProvider, Model = "gemini-embedding-001", ApiKey = "secret-key" };
}
