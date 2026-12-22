namespace PrivateRag.Evaluation;

/// <summary>Command line of the evaluation runner (see docs/phase-8.md).</summary>
public sealed record EvalOptions
{
    public string? Root { get; init; }

    public string? ConnectionString { get; init; }

    public string? Category { get; init; }

    public string? Type { get; init; }

    public string? ResultsFile { get; init; }

    public string? BaselineFile { get; init; }

    public int? Limit { get; init; }

    public int Concurrency { get; init; } = 2;

    public bool RetrievalOnly { get; init; }

    public bool NoJudge { get; init; }

    public bool ValidateOnly { get; init; }

    public bool WriteBaseline { get; init; }

    public bool Help { get; init; }

    public const string Usage = """
        Usage: dotnet run --project backend/tests/PrivateRag.Evaluation -- [options]

          --retrieval-only      only search metrics (no chat model needed)
          --no-judge            deterministic checks only (no LLM judge)
          --limit N             run the first N items
          --category NAME       only items with this category
          --type TYPE           answerable | unanswerable | follow-up
          --concurrency N       parallel items (default 2)
          --baseline FILE       compare against a baseline JSON and exit 1 on regression
          --write-baseline      write the metrics to FILE (samples/eval/baseline.json)
          --results FILE        results JSON path (default eval-results.json)
          --connection STRING   evaluation database (default PRIVATERAG_EVAL_CONNECTION)
          --root DIR            repository root (default: found from the current directory)
          --validate-only       check golden.json against the documents, no database or models
        """;

    public static EvalOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var options = new EvalOptions();
        for (var i = 0; i < args.Length; i++)
        {
            string Next(string name) => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{name} needs a value");

            options = args[i] switch
            {
                "--root" => options with { Root = Next("--root") },
                "--connection" => options with { ConnectionString = Next("--connection") },
                "--category" => options with { Category = Next("--category") },
                "--type" => options with { Type = Next("--type") },
                "--results" => options with { ResultsFile = Next("--results") },
                "--baseline" => options with { BaselineFile = Next("--baseline") },
                "--limit" => options with { Limit = int.Parse(Next("--limit"), System.Globalization.CultureInfo.InvariantCulture) },
                "--concurrency" => options with { Concurrency = Math.Clamp(int.Parse(Next("--concurrency"), System.Globalization.CultureInfo.InvariantCulture), 1, 8) },
                "--retrieval-only" => options with { RetrievalOnly = true },
                "--no-judge" => options with { NoJudge = true },
                "--validate-only" => options with { ValidateOnly = true },
                "--write-baseline" => options with { WriteBaseline = true },
                "--help" or "-h" => options with { Help = true },
                var unknown => throw new ArgumentException($"unknown option {unknown}"),
            };
        }

        return options;
    }

    /// <summary>Walks up from <paramref name="start"/> until a folder with <c>samples/eval/golden.json</c> is found.</summary>
    public static string FindRepositoryRoot(string? explicitRoot, string start)
    {
        if (!string.IsNullOrWhiteSpace(explicitRoot))
        {
            return Path.GetFullPath(explicitRoot);
        }

        for (var directory = new DirectoryInfo(Path.GetFullPath(start)); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "samples", "eval", "golden.json")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Could not find samples/eval/golden.json above " + start + "; pass --root.");
    }
}
