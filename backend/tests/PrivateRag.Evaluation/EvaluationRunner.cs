namespace PrivateRag.Evaluation;

using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PrivateRag.Api.Hosting;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Documents;
using PrivateRag.Application.Evaluation;
using PrivateRag.Application.Search;
using PrivateRag.Infrastructure;
using PrivateRag.Infrastructure.Chat;
using PrivateRag.Infrastructure.Embeddings;
using PrivateRag.Infrastructure.Persistence;
using PrivateRag.Infrastructure.Search;

/// <summary>The evaluation application: real infrastructure, ingestion worker, embedding and chat models.</summary>
public static class EvaluationRunner
{
    public const string DefaultEmbeddingModel = "bge-m3";
    public const string DefaultChatModel = "qwen2.5:7b-instruct";

    public static string OllamaEndpoint =>
        Environment.GetEnvironmentVariable("PRIVATERAG_OLLAMA_ENDPOINT") ?? "http://localhost:11434";

    public static string EmbeddingModel => Environment.GetEnvironmentVariable("PRIVATERAG_EMBEDDING_MODEL") ?? DefaultEmbeddingModel;

    public static string ChatModel => Environment.GetEnvironmentVariable("PRIVATERAG_CHAT_MODEL") ?? DefaultChatModel;

    public static IHost BuildHost(string connectionString, string storagePath)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [], EnvironmentName = "Production" });
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = connectionString,
            ["DocumentStorage:BasePath"] = storagePath,
            // Eval corpus chunking (ADR-0012, D1): about three chunks per synthetic document so retrieval is measured per passage.
            // Baselines in samples/eval/baseline.json are tied to these values; change them only together with a re-baseline.
            ["Chunking:TargetSize"] = "600",
            ["Chunking:MaxSize"] = "800",
            ["Chunking:MinSize"] = "300",
            ["Chunking:OverlapSize"] = "100",
            ["Embedding:Enabled"] = "true",
            ["Embedding:Provider"] = "ollama",
            ["Embedding:Model"] = EmbeddingModel,
            ["Embedding:Endpoint"] = OllamaEndpoint,
            ["Chat:Enabled"] = "true",
            ["Chat:Model"] = ChatModel,
            ["Chat:Endpoint"] = OllamaEndpoint,
            ["Logging:LogLevel:Default"] = "Warning",
            ["Logging:LogLevel:PrivateRag"] = "Warning",
        };
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(options => options.SingleLine = true);

        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddEmbedding(builder.Configuration);
        builder.Services.AddSearch(builder.Configuration);
        builder.Services.AddChat(builder.Configuration);
        builder.Services.AddHostedService<IngestionWorker>();
        return builder.Build();
    }

    public static async Task MigrateAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync(cancellationToken);
    }

    /// <summary>Uploads every golden document and waits until all are Ready. Throws on failure or quarantine.</summary>
    public static async Task IngestAsync(IServiceProvider services, string docsDirectory, GoldenSet golden, Action<string> log, CancellationToken cancellationToken = default)
    {
        await using (var scope = services.CreateAsyncScope())
        {
            var documents = scope.ServiceProvider.GetRequiredService<IDocumentService>();
            foreach (var document in golden.Documents)
            {
                var path = Path.Combine(docsDirectory, document.File);
                await using var stream = File.OpenRead(path);
                var upload = await documents.UploadAsync(stream, document.File, stream.Length,
                    new UploadDocumentOptions(document.DocType, document.Tags, DateOnly.Parse(document.DocumentDate, CultureInfo.InvariantCulture)),
                    cancellationToken);
                if (upload.IsDuplicate)
                {
                    throw new InvalidOperationException($"{document.File} is a duplicate; the evaluation database was not empty.");
                }

                log($"uploaded {document.File} ({upload.Document.Status})");
            }
        }

        var deadline = DateTime.UtcNow.AddMinutes(10);
        while (true)
        {
            await using var scope = services.CreateAsyncScope();
            var list = await scope.ServiceProvider.GetRequiredService<IDocumentService>().GetAllAsync(cancellationToken);
            var failed = list.FirstOrDefault(d => d.Status is "Failed" or "Quarantined");
            if (failed is not null)
            {
                throw new InvalidOperationException($"{failed.OriginalFileName}: {failed.Status} {failed.ErrorMessage ?? failed.QuarantineReason}");
            }

            if (list.Count >= golden.Documents.Count && list.All(d => d.Status == "Ready"))
            {
                return;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("documents did not become Ready: " + string.Join(", ", list.Select(d => d.OriginalFileName + "=" + d.Status)));
            }

            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        }
    }

    /// <summary>Runs the items with bounded parallelism; each item gets its own scope (scoped services are not thread safe).</summary>
    public static async Task<IReadOnlyList<ItemResult>> RunItemsAsync(
        IServiceProvider services,
        IReadOnlyList<GoldenItem> items,
        bool retrievalOnly,
        bool judgeAnswers,
        int concurrency,
        Action<string> log,
        CancellationToken cancellationToken = default)
    {
        var results = new ItemResult[items.Count];
        var done = 0;
        await Parallel.ForEachAsync(Enumerable.Range(0, items.Count), new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, concurrency),
            CancellationToken = cancellationToken,
        }, async (index, token) =>
        {
            await using var scope = services.CreateAsyncScope();
            var provider = scope.ServiceProvider;
            var evaluator = new ItemEvaluator(
                provider.GetRequiredService<ISearchService>(),
                provider.GetRequiredService<IAnswerService>(),
                provider.GetRequiredService<IConversationAnswerService>(),
                provider.GetRequiredService<IConversationStore>(),
                judgeAnswers ? new AnswerJudge(provider.GetRequiredService<IChatModel>(), TimeProvider.System, provider.GetRequiredService<ILogger<AnswerJudge>>()) : null,
                retrievalOnly,
                judgeAnswers);

            results[index] = await evaluator.RunAsync(items[index], token);
            var count = Interlocked.Increment(ref done);
            lock (results)
            {
                var result = results[index];
                log($"[{count}/{items.Count}] {result.Id} rank={Show(result.Rank)} found={Show(result.Found)} {(result.Error is null ? string.Empty : "ERROR " + result.Error)}");
            }
        });

        return results;
    }

    private static string Show<T>(T? value) => value is null ? "-" : value.ToString() ?? "-";
}
