namespace PrivateRag.Api.Errors;

using System.Text.Json;

/// <summary>Server-sent events and ProblemDetails on a raw <see cref="HttpResponse"/> (ADR-0010, ADR-0011).</summary>
internal static class SseWriter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Marks the response as a 200 event stream (call once, before the first event).</summary>
    public static void Start(HttpResponse response)
    {
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";
        response.Headers["X-Accel-Buffering"] = "no";
    }

    public static async Task WriteEventAsync(HttpResponse response, string name, object payload, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(payload, Json);
        await response.WriteAsync($"event: {name}\ndata: {json}\n\n", cancellationToken);
        await response.Body.FlushAsync(cancellationToken);
    }

    /// <summary>An error before the stream started: keep the real status code and ProblemDetails shape.</summary>
    public static async Task WriteProblemAsync(HttpResponse response, int status, string title, string detail)
    {
        response.StatusCode = status;
        response.ContentType = "application/problem+json";
        var json = JsonSerializer.Serialize(new { type = "about:blank", title, status, detail }, Json);
        await response.WriteAsync(json);
    }
}
