namespace PrivateRag.Infrastructure.Embeddings;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PrivateRag.Application.Embeddings;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Configuration;

/// <summary>
/// Google Gemini <c>models/{model}:batchEmbedContents</c> (opt-in, ADR-0003). The API key is
/// sent in the <c>x-goog-api-key</c> header, never in the URL or logs. Documents and queries
/// use RETRIEVAL_DOCUMENT / RETRIEVAL_QUERY task types, and the output size is pinned to the
/// configured (1 024) dimensions.
/// </summary>
public sealed class GeminiEmbeddingModel : HttpEmbeddingModel
{
    public const string ProviderName = EmbeddingOptions.GeminiProvider;
    public const string ApiKeyHeader = "x-goog-api-key";

    public GeminiEmbeddingModel(EmbeddingOptions options, HttpClient httpClient)
        : this(options, httpClient, delay: null, privacy: null)
    {
    }

    internal GeminiEmbeddingModel(EmbeddingOptions options, HttpClient httpClient, Func<TimeSpan, CancellationToken, Task>? delay)
        : this(options, httpClient, delay, privacy: null)
    {
    }

    /// <summary>With <paramref name="privacy"/> in LocalOnly mode the adapter refuses to be created (ADR-0015, defence in depth).</summary>
    public GeminiEmbeddingModel(EmbeddingOptions options, HttpClient httpClient, IOptions<PrivacyOptions>? privacy)
        : this(options, httpClient, delay: null, privacy)
    {
    }

    private GeminiEmbeddingModel(EmbeddingOptions options, HttpClient httpClient, Func<TimeSpan, CancellationToken, Task>? delay, IOptions<PrivacyOptions>? privacy)
        : base(options, httpClient, ProviderName, "l2", delay)
    {
        if (privacy?.Value.IsLocalOnly == true)
        {
            throw new InvalidOperationException(
                "The Gemini embedding model is a cloud service and Privacy:Mode is LocalOnly. Set Privacy:Mode to AllowCloud first.");
        }
    }

    private Uri EmbedUri => new($"{Options.ResolveEndpoint()}/v1beta/models/{Uri.EscapeDataString(ModelId)}:batchEmbedContents");

    protected override async Task<IReadOnlyList<float[]>> EmbedBatchAsync(
        IReadOnlyList<string> batch,
        EmbeddingPurpose purpose,
        CancellationToken cancellationToken)
    {
        var taskType = purpose == EmbeddingPurpose.Query ? "RETRIEVAL_QUERY" : "RETRIEVAL_DOCUMENT";
        var request = new GeminiBatchRequest(batch
            .Select(text => new GeminiEmbedRequest(
                $"models/{ModelId}",
                new GeminiContent([new GeminiPart(text)]),
                taskType,
                Dimensions))
            .ToList());

        var body = await SendAsync(
            () =>
            {
                var message = new HttpRequestMessage(HttpMethod.Post, EmbedUri) { Content = JsonContent.Create(request, options: JsonOptions) };
                message.Headers.Add(ApiKeyHeader, Options.ApiKey);
                return message;
            },
            DescribeError,
            cancellationToken);

        GeminiBatchResponse? response;
        try
        {
            response = JsonSerializer.Deserialize<GeminiBatchResponse>(body, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new EmbeddingProviderException($"Embedding provider {ProviderName} returned an unreadable response.", innerException: exception);
        }

        var vectors = response?.Embeddings?.Select(embedding => embedding.Values ?? []).ToList();
        return ValidateVectors(vectors, batch.Count);
    }

    protected override HttpRequestMessage CreateHealthRequest()
    {
        var message = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri($"{Options.ResolveEndpoint()}/v1beta/models/{Uri.EscapeDataString(ModelId)}"));
        message.Headers.Add(ApiKeyHeader, Options.ApiKey);
        return message;
    }

    private EmbeddingProviderException DescribeError(HttpStatusCode status, string body)
    {
        string? detail = null;
        try
        {
            detail = JsonSerializer.Deserialize<GeminiErrorResponse>(body, JsonOptions)?.Error?.Status;
        }
        catch (JsonException)
        {
        }

        return new EmbeddingProviderException(
            $"Embedding provider {ProviderName} rejected the request (HTTP {(int)status}{(detail is null ? "" : " " + detail)}).",
            isTransient: IsTransientStatus(status));
    }

    private sealed record GeminiBatchRequest(IReadOnlyList<GeminiEmbedRequest> Requests);

    private sealed record GeminiEmbedRequest(string Model, GeminiContent Content, string TaskType, int OutputDimensionality);

    private sealed record GeminiContent(IReadOnlyList<GeminiPart> Parts);

    private sealed record GeminiPart(string Text);

    private sealed record GeminiBatchResponse(IReadOnlyList<GeminiEmbedding>? Embeddings);

    private sealed record GeminiEmbedding(float[]? Values);

    private sealed record GeminiErrorResponse(GeminiError? Error);

    private sealed record GeminiError(string? Status, string? Message);
}
