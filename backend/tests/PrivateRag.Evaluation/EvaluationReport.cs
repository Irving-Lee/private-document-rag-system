namespace PrivateRag.Evaluation;

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PrivateRag.Application.Evaluation;

/// <summary>Aggregated metrics of one run (ADR-0012, D3). <c>null</c> = not measured (retrieval-only, no judge, no items).</summary>
public sealed record EvalMetrics(
    double? RecallAt1,
    double? RecallAt3,
    double? RecallAt8,
    double? Mrr,
    double? RefusalAccuracy,
    double? FactsAccuracy,
    double? AnswerAccuracy,
    double? Faithfulness,
    double? RewriteAccuracy,
    double? SearchP50Ms,
    double? SearchP95Ms,
    double? AnswerP50Ms,
    double? AnswerP95Ms)
{
    public IEnumerable<(string Name, double? Value)> All() =>
    [
        ("recallAt1", RecallAt1), ("recallAt3", RecallAt3), ("recallAt8", RecallAt8), ("mrr", Mrr),
        ("refusalAccuracy", RefusalAccuracy), ("factsAccuracy", FactsAccuracy), ("answerAccuracy", AnswerAccuracy),
        ("faithfulness", Faithfulness), ("rewriteAccuracy", RewriteAccuracy),
        ("searchP50Ms", SearchP50Ms), ("searchP95Ms", SearchP95Ms), ("answerP50Ms", AnswerP50Ms), ("answerP95Ms", AnswerP95Ms),
    ];

    public static readonly IReadOnlySet<string> RetrievalMetrics = new HashSet<string> { "recallAt1", "recallAt3", "recallAt8", "mrr" };

    public static EvalMetrics Compute(IReadOnlyList<ItemResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        var answering = results.Where(r => r.Type is GoldenItem.Answerable or GoldenItem.FollowUp && r.Error is null && r.Found is not null).ToList();
        var ranks = results.Where(r => r.Type is GoldenItem.Answerable or GoldenItem.FollowUp && r.Error is null && r.RetrievalChecked).Select(r => r.Rank).ToList();
        var unanswerable = results.Where(r => r.Type == GoldenItem.Unanswerable && r.Error is null && r.Refused is not null).ToList();
        var factsChecked = answering.Where(r => r.Facts is not null).ToList();
        var judged = answering.Where(r => r.Correct is not null).ToList();
        var faithfulChecked = answering.Where(r => r.Found == true && r.Faithful is not null).ToList();
        var followUps = answering.Where(r => r.Type == GoldenItem.FollowUp && r.RewriteOk is not null).ToList();
        var searchTimes = results.Where(r => r.SearchMs is not null).Select(r => r.SearchMs!.Value).ToList();
        var answerTimes = answering.Where(r => r.AnswerMs is not null).Select(r => r.AnswerMs!.Value).ToList();

        return new EvalMetrics(
            MetricsMath.Share(ranks, rank => rank is not null && rank <= 1),
            MetricsMath.Share(ranks, rank => rank is not null && rank <= 3),
            MetricsMath.Share(ranks, rank => rank is not null && rank <= 8),
            MetricsMath.Mrr(ranks),
            MetricsMath.Share(unanswerable, r => r.Refused == true),
            MetricsMath.Share(factsChecked, r => r.Facts == true),
            judged.Count == 0 ? null : judged.Count(r => r.Facts != false && r.Correct == true) / (double)judged.Count,
            MetricsMath.Share(faithfulChecked, r => r.Faithful == true),
            MetricsMath.Share(followUps, r => r.RewriteOk == true),
            MetricsMath.Percentile(searchTimes, 50),
            MetricsMath.Percentile(searchTimes, 95),
            MetricsMath.Percentile(answerTimes, 50),
            MetricsMath.Percentile(answerTimes, 95));
    }

    private static double? Rate<T>(IReadOnlyList<T> items, Func<T, bool> passed) =>
        items.Count == 0 ? null : items.Count(passed) / (double)items.Count;

    private static double? Mean(IReadOnlyList<int?> ranks) =>
        ranks.Count == 0 ? null : ranks.Sum(rank => rank is null ? 0d : 1d / rank.Value) / ranks.Count;
}

public sealed record BaselineTolerances(double Retrieval = 0.05, double Answer = 0.03);

public sealed record BaselineFile(string CreatedAt, string Mode, string EmbeddingModel, string ChatModel, int Items, BaselineTolerances Tolerances, Dictionary<string, double?> Metrics);

public static class EvaluationReport
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string WriteResults(string path, IReadOnlyList<ItemResult> results, EvalMetrics metrics, string mode, string embeddingModel, string chatModel, int errors, int judgeUndecided)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, JsonSerializer.Serialize(new
        {
            generatedAt = DateTimeOffset.UtcNow,
            mode,
            models = new { embedding = embeddingModel, chat = chatModel },
            errors,
            judgeUndecided,
            metrics,
            items = results,
        }, Json));

        var markdown = Path.ChangeExtension(full, ".md");
        File.WriteAllText(markdown, BuildMarkdown(results, metrics, mode, embeddingModel, chatModel, errors, judgeUndecided));
        return full;
    }

    public static BaselineFile WriteBaseline(string path, EvalMetrics metrics, string mode, string embeddingModel, string chatModel, int items) =>
        new(DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), mode, embeddingModel, chatModel, items,
            new BaselineTolerances(),
            metrics.All().Where(m => m.Value is not null).ToDictionary(m => m.Name, m => m.Value));

    public static BaselineFile ReadBaseline(string path)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        return JsonSerializer.Deserialize<BaselineFile>(File.ReadAllText(path), options)
            ?? throw new InvalidDataException($"{path} is empty");
    }

    /// <summary>Metrics that fell below baseline minus tolerance. Retrieval-only runs compare retrieval metrics only.</summary>
    public static IReadOnlyList<string> Regressions(BaselineFile baseline, EvalMetrics current, string mode)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        var regressions = new List<string>();
        foreach (var (name, value) in current.All())
        {
            if (value is null || !baseline.Metrics.TryGetValue(name, out var reference) || reference is null)
            {
                continue;
            }

            if (mode == "retrieval-only" && !EvalMetrics.RetrievalMetrics.Contains(name))
            {
                continue;
            }

            var tolerance = EvalMetrics.RetrievalMetrics.Contains(name) ? baseline.Tolerances.Retrieval : baseline.Tolerances.Answer;
            if (value.Value < reference.Value - tolerance)
            {
                regressions.Add($"{name}: {Format(value)} < {Format(reference)} - {tolerance.ToString("0.00", CultureInfo.InvariantCulture)}");
            }
        }

        return regressions;
    }

    public static void PrintSummary(EvalMetrics metrics, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        foreach (var (name, value) in metrics.All())
        {
            output.WriteLine($"  {name,-18} {Format(value)}");
        }
    }

    private static string Format(double? value) => value is null ? "-" : value.Value.ToString("0.000", CultureInfo.InvariantCulture);

    private static string BuildMarkdown(
        IReadOnlyList<ItemResult> results,
        EvalMetrics metrics,
        string mode,
        string embeddingModel,
        string chatModel,
        int errors,
        int judgeUndecided)
    {
        var builder = new StringBuilder("# Evaluation results\n\n");
        builder.Append(CultureInfo.InvariantCulture, $"Run {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm} UTC, mode `{mode}`, embedding `{embeddingModel}`, chat `{chatModel}`, {results.Count} items, {errors} errors, {judgeUndecided} undecided by the judge.\n\n");
        builder.Append("| Metric | Value |\n|---|---|\n");
        foreach (var (name, value) in metrics.All())
        {
            builder.Append(CultureInfo.InvariantCulture, $"| {name} | {Format(value)} |\n");
        }

        var failures = results.Where(r => r.Error is not null
            || (r.Rank is null && r.Type is not "unanswerable" && r.Found is not null)
            || r.Rank > 8
            || r.Facts == false
            || r.Correct == false
            || r.Refused == false
            || r.RewriteOk == false).ToList();
        builder.Append(CultureInfo.InvariantCulture, $"\n## Failures ({failures.Count})\n\n");
        foreach (var failure in failures)
        {
            builder.Append(CultureInfo.InvariantCulture, $"- `{failure.Id}` ({failure.Type}): rank {failure.Rank?.ToString(CultureInfo.InvariantCulture) ?? "miss"}, facts {Show(failure.Facts)}, correct {Show(failure.Correct)}, refused {Show(failure.Refused)}, rewrite {Show(failure.RewriteOk)}");
            if (failure.Error is not null)
            {
                builder.Append(" error: ").Append(failure.Error);
            }

            if (failure.JudgeReason is not null)
            {
                builder.Append(" judge: ").Append(failure.JudgeReason);
            }

            builder.Append('\n');
        }

        return builder.ToString();
    }

    private static string Show(bool? value) => value?.ToString().ToLowerInvariant() ?? "-";
}
