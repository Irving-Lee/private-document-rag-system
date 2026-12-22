namespace PrivateRag.Evaluation;

using Microsoft.Extensions.DependencyInjection;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Embeddings;
using PrivateRag.Application.Evaluation;
using PrivateRag.Infrastructure.TextExtraction;

/// <summary>
/// RAG evaluation harness (ADR-0012). Validates <c>samples/eval/golden.json</c>, ingests the synthetic
/// corpus into a fresh evaluation database and measures retrieval and answers. Exit codes:
/// 0 ok, 1 regression against the baseline, 2 invalid input or golden set, 3 models or ingestion failed.
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        EvalOptions options;
        try
        {
            options = EvalOptions.Parse(args);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            Console.Error.WriteLine(exception.Message);
            Console.Error.WriteLine(EvalOptions.Usage);
            return 2;
        }

        if (options.Help)
        {
            Console.WriteLine(EvalOptions.Usage);
            return 0;
        }

        var root = EvalOptions.FindRepositoryRoot(options.Root, Directory.GetCurrentDirectory());
        var docsDirectory = Path.Combine(root, "samples", "eval", "docs");
        var golden = GoldenSet.Load(Path.Combine(root, "samples", "eval", "golden.json"));
        Console.WriteLine($"golden set: {golden.Documents.Count} documents, {golden.Items.Count} items");

        var errors = golden.Validate(await ExtractTextsAsync(golden, docsDirectory));
        if (errors.Count > 0)
        {
            Console.Error.WriteLine("golden set is inconsistent with the documents:");
            foreach (var error in errors)
            {
                Console.Error.WriteLine("  " + error);
            }

            return 2;
        }

        foreach (var group in golden.Items.GroupBy(i => i.Type))
        {
            Console.WriteLine($"  {group.Key,-12} {group.Count()}");
        }

        if (options.ValidateOnly)
        {
            Console.WriteLine("GOLDEN OK");
            return 0;
        }

        var items = golden.Items
            .Where(i => options.Category is null || string.Equals(i.Category, options.Category, StringComparison.OrdinalIgnoreCase))
            .Where(i => options.Type is null || string.Equals(i.Type, options.Type, StringComparison.OrdinalIgnoreCase))
            .Take(options.Limit ?? int.MaxValue)
            .ToList();
        if (items.Count == 0)
        {
            Console.Error.WriteLine("no items match the filters");
            return 2;
        }

        var mode = options.RetrievalOnly ? "retrieval-only" : options.NoJudge ? "no-judge" : "full";
        var connectionString = EvalDatabase.Resolve(options.ConnectionString);
        var storage = Path.Combine(Path.GetTempPath(), "privaterag-eval-" + Guid.NewGuid().ToString("N")[..8]);
        Console.WriteLine($"mode {mode}, {items.Count} items, database {new Npgsql.NpgsqlConnectionStringBuilder(connectionString).Database}, ollama {EvaluationRunner.OllamaEndpoint}");

        try
        {
            await EvalDatabase.ResetAsync(connectionString);
        }
        catch (Exception exception) when (exception is Npgsql.NpgsqlException or TimeoutException)
        {
            Console.Error.WriteLine($"cannot prepare the evaluation database: {exception.Message}");
            return 3;
        }

        var host = EvaluationRunner.BuildHost(connectionString, storage);
        try
        {
            await host.StartAsync();
            await EvaluationRunner.MigrateAsync(host.Services);

            using (var scope = host.Services.CreateScope())
            {
                var chat = scope.ServiceProvider.GetRequiredService<IChatModel>();
                if (!options.RetrievalOnly && !await chat.CheckHealthAsync(CancellationToken.None))
                {
                    Console.Error.WriteLine($"the chat model {EvaluationRunner.ChatModel} is not reachable at {EvaluationRunner.OllamaEndpoint} (ollama serve; ollama pull {EvaluationRunner.ChatModel})");
                    return 3;
                }
            }

            Console.WriteLine($"ingesting {golden.Documents.Count} documents with {EvaluationRunner.EmbeddingModel}...");
            await EvaluationRunner.IngestAsync(host.Services, docsDirectory, golden, Console.WriteLine);

            var started = DateTimeOffset.UtcNow;
            var results = await EvaluationRunner.RunItemsAsync(host.Services, items, options.RetrievalOnly, !options.NoJudge && !options.RetrievalOnly, options.Concurrency, Console.WriteLine);
            var metrics = EvalMetrics.Compute(results);
            var errorsCount = results.Count(r => r.Error is not null);
            var judgeUndecided = results.Count(r => r.Found == true && r.Correct is null && r.Faithful is null && !options.RetrievalOnly && !options.NoJudge && r.Type is not GoldenItem.Unanswerable);

            Console.WriteLine($"\nmetrics ({mode}, {(DateTimeOffset.UtcNow - started).TotalSeconds:0} s):");
            EvaluationReport.PrintSummary(metrics, Console.Out);

            var resultsPath = EvaluationReport.WriteResults(
                options.ResultsFile ?? Path.Combine(root, "eval-results.json"), results, metrics, mode,
                EvaluationRunner.EmbeddingModel, EvaluationRunner.ChatModel, errorsCount, judgeUndecided);
            Console.WriteLine($"results: {resultsPath} and {Path.ChangeExtension(resultsPath, ".md")}");
            if (errorsCount > 0)
            {
                Console.WriteLine($"{errorsCount} item(s) failed with an error (see the results file)");
            }

            if (options.WriteBaseline)
            {
                if (options.BaselineFile is null)
                {
                    Console.Error.WriteLine("--write-baseline needs --baseline FILE");
                    return 2;
                }

                var baseline = EvaluationReport.WriteBaseline(options.BaselineFile, metrics, mode, EvaluationRunner.EmbeddingModel, EvaluationRunner.ChatModel, items.Count);
                File.WriteAllText(options.BaselineFile, System.Text.Json.JsonSerializer.Serialize(baseline, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                Console.WriteLine($"baseline written: {options.BaselineFile}");
            }

            if (options.BaselineFile is not null)
            {
                var regressions = EvaluationReport.Regressions(EvaluationReport.ReadBaseline(options.BaselineFile), metrics, mode);
                if (regressions.Count > 0)
                {
                    Console.WriteLine("REGRESSION against the baseline:");
                    foreach (var regression in regressions)
                    {
                        Console.WriteLine("  " + regression);
                    }

                    return 1;
                }

                Console.WriteLine("no regression against the baseline");
            }

            return 0;
        }
        catch (Exception exception) when (exception is InvalidOperationException or TimeoutException or ChatUnavailableException or EmbeddingProviderException)
        {
            Console.Error.WriteLine("evaluation failed: " + exception.Message);
            return 3;
        }
        finally
        {
            using var stopTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await host.StopAsync(stopTimeout.Token);
            host.Dispose();
            if (Directory.Exists(storage))
            {
                Directory.Delete(storage, recursive: true);
            }
        }
    }

    /// <summary>Text per file as the system extracts it (the extractor reads text files and PDFs).</summary>
    public static async Task<IReadOnlyDictionary<string, string>> ExtractTextsAsync(GoldenSet golden, string docsDirectory)
    {
        var extractor = new DocumentTextExtractor();
        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var document in golden.Documents)
        {
            var path = Path.Combine(docsDirectory, document.File);
            if (!File.Exists(path))
            {
                continue;
            }

            var pages = await extractor.ExtractAsync(path, Path.GetExtension(document.File));
            texts[document.File] = string.Join("\n", pages.Select(p => p.Text));
        }

        return texts;
    }
}
