namespace PrivateRag.Infrastructure.Chat;

using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using PrivateRag.Application.Chat;

/// <summary>
/// Ollama <c>POST /api/chat</c>, streaming (newline-delimited JSON) and not. Prompt and
/// answer text are never logged. Model and prompt text never appear in error messages.
/// </summary>
public sealed class OllamaChatModel : IChatModel
{
    public const string ClientName = "ollama-chat";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly TimeSpan InitialBackoff = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(8);

    private readonly ChatOptions _options;
    private readonly HttpClient _httpClient;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public OllamaChatModel(ChatOptions options, HttpClient httpClient)
        : this(options, httpClient, delay: null)
    {
    }

    internal OllamaChatModel(ChatOptions options, HttpClient httpClient, Func<TimeSpan, CancellationToken, Task>? delay)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(httpClient);
        options.Validate();
        _options = options;
        _httpClient = httpClient;
        _delay = delay ?? Task.Delay;
    }

    public string ModelId => _options.Model;

    private Uri ChatUri => new(_options.ResolveEndpoint() + "/api/chat");

    public async Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default, double? temperature = null)
    {
        for (var retry = 0; ; retry++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var request = new OllamaChatRequest(
                    ModelId,
                    messages.Select(m => new OllamaMessage(m.Role, m.Content)).ToList(),
                    Stream: false,
                    KeepAlive: _options.KeepAlive,
                    Options: new OllamaGenerationOptions(temperature ?? _options.Temperature));

                using var response = await SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                var parsed = Deserialize<OllamaChatResponse>(body);
                ThrowIfError(parsed?.Error);
                if (string.IsNullOrWhiteSpace(parsed?.Message?.Content))
                {
                    throw new ChatUnavailableException($"Answer model {ModelId} returned an empty answer.");
                }

                return parsed.Message.Content;
            }
            catch (ChatUnavailableException exception) when (exception.IsTransient && retry < _options.MaxRetries)
            {
                await _delay(Backoff(retry), cancellationToken);
            }
        }
    }

    public async IAsyncEnumerable<string> StreamAsync(
        IReadOnlyList<ChatMessage> messages,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var request = new OllamaChatRequest(
            ModelId,
            messages.Select(m => new OllamaMessage(m.Role, m.Content)).ToList(),
            Stream: true,
            KeepAlive: _options.KeepAlive,
            Options: new OllamaGenerationOptions(_options.Temperature));

        // Retries happen before the first token only: once text is shown it must not repeat.
        HttpResponseMessage response;
        StreamReader reader;
        for (var retry = 0; ; retry++)
        {
            try
            {
                response = await SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken));
                break;
            }
            catch (ChatUnavailableException exception) when (exception.IsTransient && retry < _options.MaxRetries)
            {
                await _delay(Backoff(retry), cancellationToken);
            }
        }

        using (response)
        using (reader)
        {
            while (true)
            {
                string? line;
                try
                {
                    line = await reader.ReadLineAsync(cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    yield break;
                }

                if (line is null)
                {
                    yield break;
                }

                if (line.Length == 0)
                {
                    continue;
                }

                var chunk = Deserialize<OllamaChatResponse>(line);
                ThrowIfError(chunk?.Error);
                if (chunk?.Done == true)
                {
                    yield break;
                }

                if (!string.IsNullOrEmpty(chunk?.Message?.Content))
                {
                    yield return chunk.Message.Content;
                }
            }
        }
    }

    public async Task<bool> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var response = await _httpClient.GetAsync(new Uri(_options.ResolveEndpoint() + "/api/tags"), timeout.Token);
            return response.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(OllamaChatRequest request, HttpCompletionOption completion, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, ChatUri)
            {
                Content = JsonContent.Create(request, options: JsonOptions),
            };
            response = await _httpClient.SendAsync(httpRequest, completion, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            throw new ChatUnavailableException($"Answer model did not respond within {_options.TimeoutSeconds} s.", exception) { IsTransient = true };
        }
        catch (HttpRequestException exception)
        {
            throw new ChatUnavailableException($"Ollama is unreachable at {_options.ResolveEndpoint()}.", exception) { IsTransient = true };
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var detail = TryReadError(body);
            if (response.StatusCode == HttpStatusCode.NotFound || detail?.Contains("not found", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new ChatUnavailableException($"Model '{ModelId}' is not available in Ollama. Pull it first: ollama pull {ModelId}");
            }

            var transient = response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
            throw new ChatUnavailableException($"Answer model {ModelId} rejected the request (HTTP {(int)response.StatusCode}).", null) { IsTransient = transient };
        }
    }

    private ChatUnavailableException MapOllamaError(string error) =>
        error.Contains("not found", StringComparison.OrdinalIgnoreCase)
            ? new ChatUnavailableException($"Model '{ModelId}' is not available in Ollama. Pull it first: ollama pull {ModelId}")
            : new ChatUnavailableException($"Answer model {ModelId} failed.");

    private void ThrowIfError(string? error)
    {
        if (!string.IsNullOrEmpty(error))
        {
            throw MapOllamaError(error);
        }
    }

    private static T? Deserialize<T>(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonOptions);
        }
        catch (JsonException exception)
        {
            throw new ChatUnavailableException("Ollama returned an unreadable response.", exception);
        }
    }

    private static string? TryReadError(string body)
    {
        try
        {
            return JsonSerializer.Deserialize<OllamaChatResponse>(body, JsonOptions)?.Error;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static TimeSpan Backoff(int retry) =>
        TimeSpan.FromMilliseconds(Math.Min(InitialBackoff.TotalMilliseconds * Math.Pow(2, retry), MaxBackoff.TotalMilliseconds));

    private sealed record OllamaChatRequest(string Model, IReadOnlyList<OllamaMessage> Messages, bool Stream, string? KeepAlive, OllamaGenerationOptions Options);

    private sealed record OllamaMessage(string Role, string Content);

    private sealed record OllamaGenerationOptions(double Temperature);

    private sealed record OllamaChatResponse(OllamaMessage? Message, bool Done, string? Error);
}
