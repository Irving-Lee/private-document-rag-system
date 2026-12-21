namespace PrivateRag.Infrastructure.Embeddings;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PrivateRag.Application.Embeddings;

/// <summary>
/// Ollama <c>POST /api/embed</c> (ADR-0008, D3). bge-m3 is symmetric (no query/document
/// prefixes) and returns L2-normalised 1 024-dimension vectors, so <see cref="EmbeddingPurpose"/>
/// is ignored.
/// </summary>
public sealed class OllamaEmbeddingModel : HttpEmbeddingModel
{
    public const string ProviderName = EmbeddingOptions.OllamaProvider;

    public OllamaEmbeddingModel(EmbeddingOptions options, HttpClient httpClient)
        : this(options, httpClient, delay: null)
    {
    }

    internal OllamaEmbeddingModel(EmbeddingOptions options, HttpClient httpClient, Func<TimeSpan, CancellationToken, Task>? delay)
        : base(options, httpClient, ProviderName, "l2", delay)
    {
    }

    private Uri EmbedUri => new(Options.ResolveEndpoint() + "/api/embed");

    protected override async Task<IReadOnlyList<float[]>> EmbedBatchAsync(
        IReadOnlyList<string> batch,
        EmbeddingPurpose purpose,
        CancellationToken cancellationToken)
    {
        var request = new OllamaEmbedRequest(ModelId, batch, string.IsNullOrWhiteSpace(Options.KeepAlive) ? null : Options.KeepAlive);

        var body = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Post, EmbedUri) { Content = JsonContent.Create(request, options: JsonOptions) },
            DescribeError,
            cancellationToken);

        OllamaEmbedResponse? response;
        try
        {
            response = JsonSerializer.Deserialize<OllamaEmbedResponse>(body, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new EmbeddingProviderException($"Embedding provider {ProviderName} returned an unreadable response.", innerException: exception);
        }

        return ValidateVectors(response?.Embeddings, batch.Count);
    }

    protected override HttpRequestMessage CreateHealthRequest() =>
        new(HttpMethod.Get, new Uri(Options.ResolveEndpoint() + "/api/tags"));

    private EmbeddingProviderException DescribeError(HttpStatusCode status, string body)
    {
        if (status == HttpStatusCode.NotFound)
        {
            return new EmbeddingProviderException(
                $"Model '{ModelId}' is not available in Ollama. Pull it first: ollama pull {ModelId}");
        }

        return new EmbeddingProviderException(
            $"Embedding provider {ProviderName} rejected the request (HTTP {(int)status}): {Shorten(body)}",
            isTransient: IsTransientStatus(status));
    }

    private sealed record OllamaEmbedRequest(string Model, IReadOnlyList<string> Input, string? KeepAlive);

    private sealed record OllamaEmbedResponse(IReadOnlyList<float[]>? Embeddings);
}
