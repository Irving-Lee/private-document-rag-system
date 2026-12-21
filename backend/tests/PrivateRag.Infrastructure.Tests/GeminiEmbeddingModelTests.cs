namespace PrivateRag.Infrastructure.Tests;

using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PrivateRag.Application.Embeddings;
using PrivateRag.Infrastructure.Embeddings;

public sealed class GeminiEmbeddingModelTests
{
    private static EmbeddingOptions Options() => new()
    {
        Enabled = true,
        Provider = "gemini",
        Model = "gemini-embedding-001",
        Dimensions = 1024,
        ApiKey = "secret-key-123",
        BatchSize = 4,
        MaxRetries = 1,
        TimeoutSeconds = 5,
    };

    private static string ResponseJson(int count)
    {
        var vector = JsonSerializer.Serialize(Enumerable.Repeat(0.03125, 1024));
        return $$"""{"embeddings":[{{string.Join(',', Enumerable.Range(0, count).Select(_ => "{\"values\":" + vector + "}"))}}]}""";
    }

    private static (GeminiEmbeddingModel Model, RecordingHandler Handler) Create(
        Func<HttpRequestMessage, string, int, CancellationToken, Task<HttpResponseMessage>> respond,
        EmbeddingOptions? options = null)
    {
        var handler = new RecordingHandler(respond);
        var model = new GeminiEmbeddingModel(options ?? Options(), handler.CreateClient(), (_, _) => Task.CompletedTask);
        return (model, handler);
    }

    [Fact]
    public async Task EmbedAsync_SendsTaskTypeAndDimensions_WithKeyInHeaderOnly()
    {
        var (model, handler) = Create((_, _, _, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, ResponseJson(1))));

        var vectors = await model.EmbedAsync(["Clause 12"], EmbeddingPurpose.Query);

        Assert.Equal(1024, Assert.Single(vectors).Length);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-embedding-001:batchEmbedContents", request.Uri.AbsoluteUri);
        Assert.DoesNotContain("key", request.Uri.Query, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["secret-key-123"], request.Headers["x-goog-api-key"]);

        using var json = JsonDocument.Parse(request.Body);
        var embedRequest = json.RootElement.GetProperty("requests")[0];
        Assert.Equal("models/gemini-embedding-001", embedRequest.GetProperty("model").GetString());
        Assert.Equal("RETRIEVAL_QUERY", embedRequest.GetProperty("task_type").GetString());
        Assert.Equal(1024, embedRequest.GetProperty("output_dimensionality").GetInt32());
        Assert.Equal("Clause 12", embedRequest.GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task EmbedAsync_DocumentPurpose_UsesRetrievalDocumentTask()
    {
        var (model, handler) = Create((_, _, _, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, ResponseJson(1))));

        await model.EmbedAsync(["text"], EmbeddingPurpose.Document);

        using var json = JsonDocument.Parse(handler.Requests[0].Body);
        Assert.Equal("RETRIEVAL_DOCUMENT", json.RootElement.GetProperty("requests")[0].GetProperty("task_type").GetString());
    }

    [Fact]
    public async Task EmbedAsync_RateLimit_IsRetried()
    {
        var (model, handler) = Create((_, _, attempt, _) => Task.FromResult(attempt == 1
            ? RecordingHandler.Json((HttpStatusCode)429, """{"error":{"code":429,"status":"RESOURCE_EXHAUSTED"}}""")
            : RecordingHandler.Json(HttpStatusCode.OK, ResponseJson(1))));

        Assert.Single(await model.EmbedAsync(["text"], EmbeddingPurpose.Document));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task EmbedAsync_InvalidKey_IsNotRetriedAndHidesTheKey()
    {
        var (model, handler) = Create((_, _, _, _) => Task.FromResult(
            RecordingHandler.Json(HttpStatusCode.Forbidden, """{"error":{"code":403,"status":"PERMISSION_DENIED","message":"API key not valid"}}""")));

        var exception = await Assert.ThrowsAsync<EmbeddingProviderException>(() => model.EmbedAsync(["text"], EmbeddingPurpose.Document));

        Assert.False(exception.IsTransient);
        Assert.Contains("403", exception.Message);
        Assert.Contains("PERMISSION_DENIED", exception.Message);
        Assert.DoesNotContain("secret-key-123", exception.Message);
        Assert.Single(handler.Requests);
    }
}

public sealed class EmbeddingRegistrationTests
{
    private static IConfiguration Configuration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();

    [Fact]
    public void AddEmbedding_Disabled_RegistersNoModel()
    {
        var services = new ServiceCollection();

        services.AddEmbedding(Configuration(new Dictionary<string, string?> { ["Embedding:Enabled"] = "false" }));

        using var provider = services.BuildServiceProvider();
        Assert.Null(provider.GetService<IEmbeddingModel>());
    }

    [Fact]
    public void AddEmbedding_Ollama_RegistersOllamaModel()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        services.AddEmbedding(Configuration(new Dictionary<string, string?>
        {
            ["Embedding:Enabled"] = "true",
            ["Embedding:Provider"] = "ollama",
            ["Embedding:Model"] = "bge-m3",
        }));

        using var provider = services.BuildServiceProvider();
        var model = Assert.IsType<OllamaEmbeddingModel>(provider.GetRequiredService<IEmbeddingModel>());
        Assert.Equal(("bge-m3", "ollama", 1024, "l2"), (model.ModelId, model.Provider, model.Dimensions, model.Normalization));
    }

    [Fact]
    public void AddEmbedding_WrongDimensions_FailsAtStartup()
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() => services.AddEmbedding(Configuration(new Dictionary<string, string?>
        {
            ["Embedding:Enabled"] = "true",
            ["Embedding:Dimensions"] = "768",
        })));

        Assert.Contains("vector(1024)", exception.Message);
    }

    [Fact]
    public void AddEmbedding_GeminiWithoutKey_FailsAtStartup()
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() => services.AddEmbedding(Configuration(new Dictionary<string, string?>
        {
            ["Embedding:Enabled"] = "true",
            ["Embedding:Provider"] = "gemini",
            ["Embedding:Model"] = "gemini-embedding-001",
        })));

        Assert.Contains("Embedding:ApiKey", exception.Message);
    }
}
