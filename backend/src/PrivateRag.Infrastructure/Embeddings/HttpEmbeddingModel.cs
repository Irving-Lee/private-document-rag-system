namespace PrivateRag.Infrastructure.Embeddings;

using System.Net;
using System.Text.Json;
using PrivateRag.Application.Embeddings;

/// <summary>
/// Shared plumbing for HTTP embedding providers: splits inputs into
/// <see cref="EmbeddingOptions.BatchSize"/> batches, retries transient failures with
/// exponential backoff, and checks that every response vector has the configured size.
/// Subclasses implement one batch call. Implementations never log input text.
/// </summary>
public abstract class HttpEmbeddingModel : IEmbeddingModel
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private static readonly TimeSpan InitialBackoff = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(8);

    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    protected HttpEmbeddingModel(
        EmbeddingOptions options,
        HttpClient httpClient,
        string provider,
        string normalization,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(httpClient);
        options.Validate();

        Options = options;
        HttpClient = httpClient;
        ModelId = options.Model;
        Provider = provider;
        Dimensions = options.Dimensions;
        Normalization = normalization;
        _delay = delay ?? Task.Delay;
    }

    protected EmbeddingOptions Options { get; }

    protected HttpClient HttpClient { get; }

    public string ModelId { get; }

    public string Provider { get; }

    public int Dimensions { get; }

    public string Normalization { get; }

    public async Task<IReadOnlyList<float[]>> EmbedAsync(
        IReadOnlyList<string> inputs,
        EmbeddingPurpose purpose,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        var results = new List<float[]>(inputs.Count);
        for (var offset = 0; offset < inputs.Count; offset += Options.BatchSize)
        {
            var batch = inputs.Skip(offset).Take(Options.BatchSize).ToList();
            results.AddRange(await ExecuteWithRetriesAsync(() => EmbedBatchAsync(batch, purpose, cancellationToken), cancellationToken));
        }

        return results;
    }

    protected abstract Task<IReadOnlyList<float[]>> EmbedBatchAsync(
        IReadOnlyList<string> batch,
        EmbeddingPurpose purpose,
        CancellationToken cancellationToken);

    /// <summary>A cheap request that answers 2xx when the provider is up (no input text).</summary>
    protected abstract HttpRequestMessage CreateHealthRequest();

    public async Task<bool> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = CreateHealthRequest();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Min(Options.TimeoutSeconds, 10)));
            using var response = await HttpClient.SendAsync(request, timeout.Token);
            return response.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Down, slow, DNS failure or TLS error: all mean "not reachable" for the status card.
            return false;
        }
    }

    /// <summary>Backoff before retry number <paramref name="retry"/> (0-based): 0.5 s, 1 s, 2 s … 8 s.</summary>
    internal static TimeSpan Backoff(int retry)
    {
        var milliseconds = InitialBackoff.TotalMilliseconds * Math.Pow(2, retry);
        return TimeSpan.FromMilliseconds(Math.Min(milliseconds, MaxBackoff.TotalMilliseconds));
    }

    private async Task<IReadOnlyList<float[]>> ExecuteWithRetriesAsync(
        Func<Task<IReadOnlyList<float[]>>> action,
        CancellationToken cancellationToken)
    {
        for (var retry = 0; ; retry++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                return await action();
            }
            catch (EmbeddingProviderException exception) when (exception.IsTransient && retry < Options.MaxRetries)
            {
                await _delay(Backoff(retry), cancellationToken);
            }
        }
    }

    /// <summary>
    /// Sends one request and reads the body. Network errors and timeouts become transient
    /// <see cref="EmbeddingProviderException"/>s; non-success status codes are mapped by
    /// <paramref name="describeError"/>.
    /// </summary>
    protected async Task<string> SendAsync(
        Func<HttpRequestMessage> createRequest,
        Func<HttpStatusCode, string, EmbeddingProviderException> describeError,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            using var request = createRequest();
            response = await HttpClient.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            throw new EmbeddingProviderException(
                $"Embedding provider {Provider} did not respond within {Options.TimeoutSeconds} s.",
                isTransient: true,
                exception);
        }
        catch (HttpRequestException exception)
        {
            throw new EmbeddingProviderException(
                $"Embedding provider {Provider} is unreachable at {Options.ResolveEndpoint()}.",
                isTransient: true,
                exception);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw describeError(response.StatusCode, body);
            }

            return body;
        }
    }

    protected IReadOnlyList<float[]> ValidateVectors(IReadOnlyList<float[]>? vectors, int expectedCount)
    {
        if (vectors is null || vectors.Count != expectedCount)
        {
            throw new EmbeddingProviderException(
                $"Embedding provider {Provider} (model {ModelId}) returned {vectors?.Count ?? 0} vectors for {expectedCount} inputs.");
        }

        foreach (var vector in vectors)
        {
            if (vector is null || vector.Length != Dimensions)
            {
                throw new EmbeddingProviderException(
                    $"Embedding provider {Provider} (model {ModelId}) returned a vector with {vector?.Length ?? 0} dimensions; expected {Dimensions}.");
            }

            if (!vector.All(float.IsFinite))
            {
                throw new EmbeddingProviderException($"Embedding provider {Provider} (model {ModelId}) returned a vector with non-finite values.");
            }
        }

        return vectors;
    }

    protected static bool IsTransientStatus(HttpStatusCode status) =>
        status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)status >= 500;

    protected static string Shorten(string text) => text.Length <= 300 ? text : text[..300] + "…";
}
