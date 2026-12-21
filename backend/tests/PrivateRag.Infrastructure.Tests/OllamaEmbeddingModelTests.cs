namespace PrivateRag.Infrastructure.Tests;

using System.Net;
using System.Text.Json;
using PrivateRag.Application.Embeddings;
using PrivateRag.Infrastructure.Embeddings;

public sealed class OllamaEmbeddingModelTests
{
    private static EmbeddingOptions Options(int batchSize = 2, int maxRetries = 2) => new()
    {
        Enabled = true,
        Provider = "ollama",
        Model = "bge-m3",
        Dimensions = 1024,
        Endpoint = "http://ollama.test:11434/",
        BatchSize = batchSize,
        MaxRetries = maxRetries,
        TimeoutSeconds = 5,
        KeepAlive = "5m",
    };

    private static string VectorJson(int seed, int dims = 1024)
    {
        var values = Enumerable.Range(0, dims).Select(i => (i == seed ? 1.0 : 0.0));
        return JsonSerializer.Serialize(values);
    }

    private static string EmbeddingsJson(int count, int dims = 1024) =>
        $$"""{"model":"bge-m3","embeddings":[{{string.Join(',', Enumerable.Range(0, count).Select(i => VectorJson(i, dims)))}}],"prompt_eval_count":42}""";

    private static (OllamaEmbeddingModel Model, RecordingHandler Handler, List<TimeSpan> Delays) Create(
        Func<HttpRequestMessage, string, int, CancellationToken, Task<HttpResponseMessage>> respond,
        EmbeddingOptions? options = null)
    {
        var handler = new RecordingHandler(respond);
        var delays = new List<TimeSpan>();
        var model = new OllamaEmbeddingModel(
            options ?? Options(),
            handler.CreateClient(),
            (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            });
        return (model, handler, delays);
    }

    [Fact]
    public async Task EmbedAsync_SplitsIntoBatchesAndKeepsOrder()
    {
        var (model, handler, _) = Create((_, body, _, _) =>
        {
            using var json = JsonDocument.Parse(body);
            var count = json.RootElement.GetProperty("input").GetArrayLength();
            return Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, EmbeddingsJson(count)));
        });

        var vectors = await model.EmbedAsync(["a", "b", "c", "d", "e"], EmbeddingPurpose.Document);

        Assert.Equal(5, vectors.Count);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(new Uri("http://ollama.test:11434/api/embed"), handler.Requests[0].Uri);
        Assert.Equal(HttpMethod.Post, handler.Requests[0].Method);

        using var first = JsonDocument.Parse(handler.Requests[0].Body);
        Assert.Equal("bge-m3", first.RootElement.GetProperty("model").GetString());
        Assert.Equal("5m", first.RootElement.GetProperty("keep_alive").GetString());
        Assert.Equal(2, first.RootElement.GetProperty("input").GetArrayLength());

        using var last = JsonDocument.Parse(handler.Requests[2].Body);
        Assert.Equal("e", last.RootElement.GetProperty("input")[0].GetString());

        // Each batch is numbered from 0: batch 3 is [e], batch 2 is [c, d].
        Assert.Equal(1f, vectors[3][1]);
        Assert.Equal(1f, vectors[4][0]);
    }

    [Fact]
    public async Task EmbedAsync_RetriesTransientFailuresWithBackoff()
    {
        var (model, handler, delays) = Create((_, _, attempt, _) => Task.FromResult(attempt < 3
            ? RecordingHandler.Json(HttpStatusCode.ServiceUnavailable, """{"error":"loading model"}""")
            : RecordingHandler.Json(HttpStatusCode.OK, EmbeddingsJson(1))));

        var vectors = await model.EmbedAsync(["lease"], EmbeddingPurpose.Document);

        Assert.Single(vectors);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal([TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1)], delays);
    }

    [Fact]
    public async Task EmbedAsync_ExhaustedRetries_ThrowsTransientException()
    {
        var (model, handler, _) = Create(
            (_, _, _, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.InternalServerError, "boom")),
            Options(maxRetries: 2));

        var exception = await Assert.ThrowsAsync<EmbeddingProviderException>(() => model.EmbedAsync(["x"], EmbeddingPurpose.Document));

        Assert.True(exception.IsTransient);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Contains("HTTP 500", exception.Message);
    }

    [Fact]
    public async Task EmbedAsync_MissingModel_IsNotRetriedAndExplainsHowToPullIt()
    {
        var (model, handler, delays) = Create((_, _, _, _) =>
            Task.FromResult(RecordingHandler.Json(HttpStatusCode.NotFound, """{"error":"model \"bge-m3\" not found"}""")));

        var exception = await Assert.ThrowsAsync<EmbeddingProviderException>(() => model.EmbedAsync(["x"], EmbeddingPurpose.Document));

        Assert.False(exception.IsTransient);
        Assert.Contains("ollama pull bge-m3", exception.Message);
        Assert.Single(handler.Requests);
        Assert.Empty(delays);
    }

    [Theory]
    [InlineData(2, 1024)]  // too many vectors
    [InlineData(1, 768)]   // wrong dimensions
    public async Task EmbedAsync_UnusableResponse_Throws(int count, int dims)
    {
        var (model, _, _) = Create((_, _, _, _) =>
            Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, EmbeddingsJson(count, dims))));

        var exception = await Assert.ThrowsAsync<EmbeddingProviderException>(() => model.EmbedAsync(["only one"], EmbeddingPurpose.Document));

        Assert.False(exception.IsTransient);
        Assert.Contains("bge-m3", exception.Message);
    }

    [Fact]
    public async Task EmbedAsync_MalformedJson_Throws()
    {
        var (model, _, _) = Create((_, _, _, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, "not json")));

        await Assert.ThrowsAsync<EmbeddingProviderException>(() => model.EmbedAsync(["x"], EmbeddingPurpose.Document));
    }

    [Fact]
    public async Task EmbedAsync_Timeout_IsTransientAndSaysSo()
    {
        var handler = new RecordingHandler(async (_, _, _, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return RecordingHandler.Json(HttpStatusCode.OK, EmbeddingsJson(1));
        });
        var model = new OllamaEmbeddingModel(Options(maxRetries: 0), handler.CreateClient(TimeSpan.FromMilliseconds(50)), (_, _) => Task.CompletedTask);

        var exception = await Assert.ThrowsAsync<EmbeddingProviderException>(() => model.EmbedAsync(["x"], EmbeddingPurpose.Document));

        Assert.True(exception.IsTransient);
        Assert.Contains("did not respond", exception.Message);
    }

    [Fact]
    public async Task EmbedAsync_CallerCancellation_Propagates()
    {
        var handler = new RecordingHandler(async (_, _, _, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return RecordingHandler.Json(HttpStatusCode.OK, EmbeddingsJson(1));
        });
        var model = new OllamaEmbeddingModel(Options(maxRetries: 3), handler.CreateClient(), (_, _) => Task.CompletedTask);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => model.EmbedAsync(["x"], EmbeddingPurpose.Document, cts.Token));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task EmbedAsync_NetworkError_IsTransient()
    {
        var (model, _, _) = Create((_, _, _, _) => throw new HttpRequestException("connection refused"), Options(maxRetries: 1));

        var exception = await Assert.ThrowsAsync<EmbeddingProviderException>(() => model.EmbedAsync(["x"], EmbeddingPurpose.Document));

        Assert.True(exception.IsTransient);
        Assert.Contains("unreachable", exception.Message);
    }

    [Fact]
    public async Task EmbedAsync_EmptyInput_MakesNoRequest()
    {
        var (model, handler, _) = Create((_, _, _, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, "{}")));

        Assert.Empty(await model.EmbedAsync([], EmbeddingPurpose.Document));
        Assert.Empty(handler.Requests);
    }
}
