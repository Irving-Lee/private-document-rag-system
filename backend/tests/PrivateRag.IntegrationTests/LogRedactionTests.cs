namespace PrivateRag.IntegrationTests;

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PrivateRag.Api;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Embeddings;
using PrivateRag.TestSupport;

/// <summary>
/// Vault §11 "Leaky logs": never log document text or full prompts; log IDs and metrics only.
/// Runs a real upload, search and answer through the API with a capturing logger and asserts that
/// the document text, the question, the answer, the chunks and the API token never appear in a log line.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class LogRedactionTests
{
    private readonly ApiFixture _fixture;

    public LogRedactionTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Document_text_questions_answers_and_the_api_token_never_reach_the_logs()
    {
        if (!_fixture.Available)
        {
            return;
        }

        var secret = "SENTINEL" + Guid.NewGuid().ToString("N")[..12];
        var token = "redaction-token-" + Guid.NewGuid().ToString("N");
        var question = $"Where is the {secret} stored?";
        var answerText = $"The {secret} is stored in the {secret}-box [1].";
        var logs = new ConcurrentQueue<string>();
        using var provider = new CapturingLoggerProvider(logs);
        var chat = new FakeChatModel { Answer = _ => answerText };

        await using var api = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", _fixture.ConnectionString);
            builder.UseSetting("DocumentStorage:BasePath", System.IO.Path.Combine(System.IO.Path.GetTempPath(), "privaterag-it-logs-" + Guid.NewGuid().ToString("N")));
            builder.UseSetting("Urls", "http://localhost:0");
            builder.UseSetting("Encryption:MasterKey", ApiFixture.TestKey);
            builder.UseSetting("Auth:ApiToken", token);
            builder.UseSetting("Embedding:Enabled", "true");
            builder.UseSetting("Embedding:Provider", "ollama");
            builder.UseSetting("Embedding:Model", _fixture.Embedding.ModelId);
            builder.UseSetting("Chat:Enabled", "true");
            builder.UseSetting("Chat:Model", chat.ModelId);
            builder.UseSetting("Chat:MinEvidenceSimilarity", "0");
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IStartupFilter, LoopbackRemoteIpFilter>();
                services.AddSingleton<ILoggerProvider>(provider);
            });
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmbeddingModel>();
                services.AddSingleton<IEmbeddingModel>(_fixture.Embedding);
                services.RemoveAll<IChatModel>();
                services.AddSingleton<IChatModel>(chat);
            });
        });

        // Without the token: rejected, and still nothing sensitive logged.
        using var anonymous = api.CreateClient();
        var unauthorized = await anonymous.GetAsync("/api/documents");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

        var text = $"# Redaction check\n\nThe {secret} is kept in the {secret}-box.\n";
        var upload = await TestApi.UploadAsync(client, $"redaction-{Guid.NewGuid():N}.md", text);
        upload.EnsureSuccessStatusCode();
        var id = (await upload.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await TestApi.WaitForStatusAsync(client, id, "Ready");

        var ask = await client.PostAsJsonAsync("/api/ask", new { question }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(HttpStatusCode.OK, ask.StatusCode);
        var answer = await ask.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(answerText, answer.GetProperty("answer").GetString());

        // Streaming answers log through the same path.
        var stream = await client.PostAsJsonAsync("/api/ask/stream", new { question }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(HttpStatusCode.OK, stream.StatusCode);
        _ = await stream.Content.ReadAsStringAsync();

        // A conversation turn stores and reloads the same text.
        var conversation = await client.PostAsJsonAsync("/api/conversations", new { }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        conversation.EnsureSuccessStatusCode();

        var captured = logs.ToArray();
        // Sanity: the capture really saw the ingestion pipeline's own log lines.
        Assert.Contains(captured, line => line.Contains($"Ingested document {id}", StringComparison.Ordinal));

        string[] secrets = [secret, token, question, answerText];
        var leaks = captured
            .SelectMany(line => secrets.Where(line.Contains).Select(secret => secret))
            .Distinct()
            .ToList();
        Assert.True(leaks.Count == 0,
            $"Sensitive values reached the logs: {string.Join(", ", leaks)}. First leaking line: " +
            captured.FirstOrDefault(line => secrets.Any(line.Contains)));
    }

    private sealed class CapturingLoggerProvider(ConcurrentQueue<string> sink) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, sink);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(string category, ConcurrentQueue<string> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var line = new StringBuilder(category).Append(' ').Append(logLevel).Append(": ").Append(formatter(state, exception));

                // Structured values (template arguments) are logged as state, not only in the formatted text.
                if (state is IEnumerable<KeyValuePair<string, object?>> values)
                {
                    foreach (var (key, value) in values)
                    {
                        line.Append(" | ").Append(key).Append('=').Append(value);
                    }
                }

                if (exception is not null)
                {
                    line.Append(" | EXCEPTION ").Append(exception);
                }

                sink.Enqueue(line.ToString());
            }
        }
    }
}
