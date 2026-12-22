namespace PrivateRag.Infrastructure.Tests;

using System.Net;
using System.Text;
using System.Text.Json;
using PrivateRag.Application.Chat;
using PrivateRag.Infrastructure.Chat;

/// <summary>Phase 6: Ollama <c>/api/chat</c> adapter (request shape, streaming, errors, retries).</summary>
public sealed class OllamaChatModelTests
{
    private static readonly IReadOnlyList<ChatMessage> Prompt =
        [ChatMessage.System("rules"), ChatMessage.User("Question: rent?")];

    private static OllamaChatModel Create(RecordingHandler handler, Action<ChatOptions>? configure = null)
    {
        var options = new ChatOptions { Enabled = true };
        configure?.Invoke(options);
        // Retries must not slow the tests down.
        return new OllamaChatModel(options, handler.CreateClient(), (_, _) => Task.CompletedTask);
    }

    [Fact]
    public async Task Complete_sends_snake_case_request_and_returns_the_content()
    {
        var handler = new RecordingHandler((_, _, _, _) => Task.FromResult(
            RecordingHandler.Json(HttpStatusCode.OK, """{"model":"qwen2.5:7b-instruct","message":{"role":"assistant","content":"The rent is 2,400 [1]."},"done":true}""")));

        var answer = await Create(handler).CompleteAsync(Prompt);

        Assert.Equal("The rent is 2,400 [1].", answer);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("http://localhost:11434/api/chat", request.Uri.ToString());
        using var body = JsonDocument.Parse(request.Body);
        var root = body.RootElement;
        Assert.Equal("qwen2.5:7b-instruct", root.GetProperty("model").GetString());
        Assert.False(root.GetProperty("stream").GetBoolean());
        Assert.Equal("10m", root.GetProperty("keep_alive").GetString());
        Assert.Equal(0.2, root.GetProperty("options").GetProperty("temperature").GetDouble());
        var messages = root.GetProperty("messages").EnumerateArray().ToArray();
        Assert.Equal(["system", "user"], messages.Select(m => m.GetProperty("role").GetString()));
        Assert.Equal("rules", messages[0].GetProperty("content").GetString());
    }

    [Fact]
    public async Task Stream_reads_newline_delimited_json_until_done()
    {
        var ndjson =
            """{"message":{"content":"The rent "},"done":false}""" + "\n" +
            """{"message":{"content":"is 2,400 [1]."},"done":false}""" + "\n\n" +
            """{"message":{"content":""},"done":true}""";
        var handler = new RecordingHandler((_, _, _, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(ndjson, Encoding.UTF8, "application/x-ndjson") }));

        var pieces = new List<string>();
        await foreach (var piece in Create(handler).StreamAsync(Prompt))
        {
            pieces.Add(piece);
        }

        Assert.Equal(["The rent ", "is 2,400 [1]."], pieces);
        using var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        Assert.True(body.RootElement.GetProperty("stream").GetBoolean());
    }

    [Fact]
    public async Task Missing_model_gives_pull_instructions()
    {
        var handler = new RecordingHandler((_, _, _, _) => Task.FromResult(
            RecordingHandler.Json(HttpStatusCode.NotFound, """{"error":"model \"qwen2.5:7b-instruct\" not found, try pulling it first"}""")));

        var exception = await Assert.ThrowsAsync<ChatUnavailableException>(() => Create(handler).CompleteAsync(Prompt));

        Assert.Contains("ollama pull qwen2.5:7b-instruct", exception.Message);
        Assert.Single(handler.Requests); // not retried: pulling is a manual fix
    }

    [Fact]
    public async Task Unreachable_ollama_is_transient_and_retried_then_reported()
    {
        var handler = new RecordingHandler((_, _, _, _) => throw new HttpRequestException("Connection refused (localhost:11434)"));

        var exception = await Assert.ThrowsAsync<ChatUnavailableException>(() => Create(handler, o => o.MaxRetries = 2).CompleteAsync(Prompt));

        Assert.True(exception.IsTransient);
        Assert.Contains("unreachable", exception.Message);
        Assert.DoesNotContain("Connection refused", exception.Message);
        Assert.Equal(3, handler.Requests.Count); // first try + 2 retries
    }

    [Fact]
    public async Task Server_error_is_retried_and_can_succeed()
    {
        var handler = new RecordingHandler((_, _, attempt, _) => Task.FromResult(attempt == 1
            ? RecordingHandler.Json(HttpStatusCode.ServiceUnavailable, """{"error":"loading"}""")
            : RecordingHandler.Json(HttpStatusCode.OK, """{"message":{"content":"ok [1]"},"done":true}""")));

        Assert.Equal("ok [1]", await Create(handler).CompleteAsync(Prompt));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Stream_error_chunk_surfaces_as_unavailable()
    {
        var handler = new RecordingHandler((_, _, _, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"error":"model 'x' not found"}""" + "\n", Encoding.UTF8) }));

        await Assert.ThrowsAsync<ChatUnavailableException>(async () =>
        {
            await foreach (var _ in Create(handler).StreamAsync(Prompt))
            {
            }
        });
    }

    [Fact]
    public async Task Health_checks_api_tags()
    {
        var up = new RecordingHandler((_, _, _, _) => Task.FromResult(RecordingHandler.Json(HttpStatusCode.OK, """{"models":[]}""")));
        var down = new RecordingHandler((_, _, _, _) => throw new HttpRequestException("down"));

        Assert.True(await Create(up).CheckHealthAsync());
        Assert.Equal("http://localhost:11434/api/tags", up.Requests.Single().Uri.ToString());
        Assert.False(await Create(down).CheckHealthAsync());
    }
}
