namespace PrivateRag.Application.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using PrivateRag.Application.Evaluation;
using PrivateRag.TestSupport;

/// <summary>Phase 8 (ADR-0012): evaluation metrics, golden set validation and matching, answer judge.</summary>
public sealed class MetricsMathTests
{
    [Fact]
    public void Recall_at_k_counts_ranks_up_to_k_and_treats_misses_as_failures()
    {
        int?[] ranks = [1, 2, null, 9];

        Assert.Equal(0.25, MetricsMath.RecallAt(ranks, 1));
        Assert.Equal(0.5, MetricsMath.RecallAt(ranks, 3));
        Assert.Equal(0.5, MetricsMath.RecallAt(ranks, 8)); // rank 9 is outside k = 8
        Assert.Equal(0.75, MetricsMath.RecallAt(ranks, 9));
        Assert.Null(MetricsMath.RecallAt([], 8));
        Assert.Throws<ArgumentOutOfRangeException>(() => MetricsMath.RecallAt(ranks, 0));
    }

    [Fact]
    public void Mrr_averages_reciprocal_ranks_and_is_zero_for_misses()
    {
        Assert.Equal(0.5, MetricsMath.Mrr(new int?[] { 1, null, 2 })); // (1 + 0 + 0.5) / 3
        Assert.Equal(0d, MetricsMath.Mrr(new int?[] { null }));
        Assert.Null(MetricsMath.Mrr([]));
    }

    [Fact]
    public void Share_is_null_without_items_and_a_fraction_otherwise()
    {
        Assert.Null(MetricsMath.Share(Array.Empty<int>(), _ => true));
        Assert.Equal(2d / 3, MetricsMath.Share(new[] { true, false, true }, x => x));
    }

    [Fact]
    public void Percentile_is_nearest_rank_on_unsorted_values()
    {
        long[] values = [300, 100, 200];

        Assert.Equal(200, MetricsMath.Percentile(values, 50)); // nearest rank: ceil(0.5 * 3) = 2nd value
        Assert.Equal(300, MetricsMath.Percentile(values, 95));
        Assert.Equal(100, MetricsMath.Percentile(values, 1));
        Assert.Equal(42, MetricsMath.Percentile(new long[] { 42 }, 99));
        Assert.Null(MetricsMath.Percentile([], 50));
        Assert.Throws<ArgumentOutOfRangeException>(() => MetricsMath.Percentile(values, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => MetricsMath.Percentile(values, 101));
    }
}

public sealed class GoldenSetMatchingTests
{
    [Theory]
    [InlineData("The rent is 1,450 euro.", "the rent is 1450 euro")]
    [InlineData("The rent is 1.450 euro.", "the rent is 1450 euro")]
    [InlineData("60 days' written notice", "60 days written notice")]
    [InlineData("500 Mbit/s download", "500 mbits download")]
    [InlineData("dpo@example-stream.test", "dpo@examplestreamtest")]
    [InlineData("  Line\nbreaks\tand   spaces ", "line breaks and spaces")]
    [InlineData("Don\u2019t", "dont")]
    [InlineData("Check this_out now", "check this_out now")]
    public void Normalize_ignores_case_punctuation_and_number_format(string text, string expected) =>
        Assert.Equal(expected, GoldenSet.Normalize(text));

    [Fact]
    public void Terms_offer_alternatives()
    {
        const string answer = "You get 1 month of notice.";

        Assert.True(GoldenSet.ContainsTerm(GoldenSet.Normalize(answer), "one month|1 month"));
        Assert.False(GoldenSet.ContainsTerm(GoldenSet.Normalize(answer), "two months|2 months"));
        Assert.False(GoldenSet.ContainsTerm("anything", "|"));
    }

    [Fact]
    public void Relevance_needs_the_expected_document_and_the_first_evidence_passage()
    {
        var expected = new ExpectedAnswer("lease-2024.md", ["The monthly rent is 1,450 euro"], []);

        Assert.True(GoldenSet.IsRelevant(expected, "LEASE-2024.MD", "## Clause 2. Rent\n\nThe monthly rent is 1,450 euro excluding utilities."));
        Assert.False(GoldenSet.IsRelevant(expected, "renewal-letter-2025.pdf", "The monthly rent is 1,450 euro"));
        Assert.False(GoldenSet.IsRelevant(expected, "lease-2024.md", "## Clause 5. Pets\n\nPets are not allowed."));
    }
}

public sealed class GoldenSetValidationTests
{
    private static readonly GoldenDocument Document = new("lease.md", "Lease", ["eval"], "2024-03-01");

    private static IReadOnlyDictionary<string, string> Texts() => new Dictionary<string, string>
    {
        ["lease.md"] = "# Lease\n\n## Clause 2. Rent\n\nThe monthly rent is 1,450 euro. Pets are not allowed.",
    };

    private static GoldenItem Item(ExpectedAnswer? expected = null, IReadOnlyList<string>? absent = null, GoldenFilters? filters = null,
        IReadOnlyList<GoldenHistory>? history = null, IReadOnlyList<string>? rewrite = null, string type = GoldenItem.Answerable) =>
        new("i1", type, "amounts", "What is the rent?", filters, expected ?? new ExpectedAnswer("lease.md", ["monthly rent is 1,450 euro"], ["1,450"]),
            absent, history, rewrite);

    private static IReadOnlyList<string> Validate(params GoldenItem[] items) =>
        new GoldenSet(1, [Document], items).Validate(Texts());

    [Fact]
    public void A_consistent_item_has_no_errors() => Assert.Empty(Validate(Item()));

    [Fact]
    public void Invented_evidence_or_answer_terms_are_errors()
    {
        var errors = Validate(Item(new ExpectedAnswer("lease.md", ["monthly rent is 1,500 euro"], ["1,500"])));

        Assert.Contains(errors, e => e.Contains("evidence not found", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("answer term not found", StringComparison.Ordinal));
    }

    [Fact]
    public void Also_documents_accept_answer_terms_from_older_versions_only_when_listed()
    {
        var documents = new[] { Document, new GoldenDocument("old.md", "Lease", ["eval"], "2020-03-01") };
        var texts = new Dictionary<string, string> { ["lease.md"] = Texts()["lease.md"], ["old.md"] = "The monthly rent is 1,200 euro." };
        GoldenItem Conflict(IReadOnlyList<string>? also) => new("i1", GoldenItem.Answerable, "conflict", "q", null,
            new ExpectedAnswer("lease.md", ["monthly rent is 1,450 euro"], ["1,450", "1,200"], also), null, null, null);

        Assert.Empty(new GoldenSet(1, documents, [Conflict(["old.md"])]).Validate(texts));
        Assert.Contains(new GoldenSet(1, documents, [Conflict(null)]).Validate(texts), e => e.Contains("answer term not found", StringComparison.Ordinal));
        Assert.Contains(new GoldenSet(1, documents, [Conflict(["missing.md"])]).Validate(texts), e => e.Contains("unknown document missing.md", StringComparison.Ordinal));
    }

    [Fact]
    public void Unknown_documents_duplicate_ids_and_missing_documents_are_errors()
    {
        var unknown = new GoldenItem("i1", GoldenItem.Answerable, "x", "q", null, new ExpectedAnswer("other.md", ["x"], []), null, null, null);

        Assert.Contains(Validate(unknown), e => e.Contains("unknown document other.md", StringComparison.Ordinal));
        Assert.Contains(Validate(Item(), Item()), e => e.Contains("duplicate item id i1", StringComparison.Ordinal));

        var missing = new GoldenSet(1, [new GoldenDocument("nope.md", "Lease", ["eval"], "2024-03-01")], []).Validate(Texts());
        Assert.Contains(missing, e => e.Contains("missing document nope.md", StringComparison.Ordinal));
    }

    [Fact]
    public void Unanswerable_absent_terms_must_not_occur_in_the_corpus()
    {
        var item = Item(absent: ["parking fee"], type: GoldenItem.Unanswerable);

        Assert.Empty(Validate(item));
        var errors = Validate(item with { Absent = ["pets"] });
        Assert.Contains(errors, e => e.Contains("absent term 'pets' occurs", StringComparison.Ordinal));
    }

    [Fact]
    public void Filters_must_not_exclude_the_expected_document()
    {
        var item = Item(filters: new GoldenFilters(DocTypes: ["Insurance"]));

        Assert.Contains(Validate(item), e => e.Contains("docType filter excludes lease.md", StringComparison.Ordinal));
        Assert.Empty(Validate(Item(filters: new GoldenFilters(DocTypes: ["lease"], Tags: ["eval"], DocumentDateFrom: "2024-01-01", DocumentDateTo: "2024-12-31"))));
        Assert.Contains(Validate(Item(filters: new GoldenFilters(DocumentDateFrom: "2024-04-01"))), e => e.Contains("date-from filter", StringComparison.Ordinal));
    }

    [Fact]
    public void Follow_ups_need_history_and_rewrite_terms_from_the_expected_document()
    {
        var history = new[] { new GoldenHistory("What is the rent?", new ExpectedAnswer("lease.md", ["monthly rent is 1,450 euro"], [])) };

        Assert.Empty(Validate(Item(history: history, rewrite: ["rent|price"], type: GoldenItem.FollowUp)));
        Assert.Contains(Validate(Item(rewrite: ["rent"], type: GoldenItem.FollowUp)), e => e.Contains("needs history", StringComparison.Ordinal));
        Assert.Contains(Validate(Item(history: history, rewrite: ["deposit"], type: GoldenItem.FollowUp)), e => e.Contains("rewrite term deposit never occurs", StringComparison.Ordinal));
    }

    [Fact]
    public void The_real_golden_set_loads_with_the_expected_shape()
    {
        var path = FindGoldenSet();
        var golden = GoldenSet.Load(path);

        Assert.Equal(1, golden.Version);
        Assert.Equal(16, golden.Documents.Count);
        Assert.Equal(93, golden.Items.Count);
        Assert.Equal(73, golden.Items.Count(i => i.Type == GoldenItem.Answerable));
        Assert.Equal(12, golden.Items.Count(i => i.Type == GoldenItem.Unanswerable));
        Assert.Equal(8, golden.Items.Count(i => i.Type == GoldenItem.FollowUp));
        Assert.Equal(3, golden.Items.Count(i => i.Category == "injection"));
        // Phase 12: a conflict item whose second answer term comes from the older version (alsoDocuments).
        var conflict = Assert.Single(golden.Items, i => i.Category == "conflict");
        Assert.Equal(["car-insurance-2022.md"], conflict.Expected!.AlsoDocuments);
        Assert.Contains(golden.Documents, d => d.File == "landlord-portal-newsletter.md");
        Assert.Contains(golden.Documents, d => d.File.EndsWith(".png", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(golden.Documents, d => d.File.EndsWith(".docx", StringComparison.OrdinalIgnoreCase));
        Assert.All(golden.Items.Where(i => i.Type == GoldenItem.FollowUp), i => Assert.NotEmpty(i.History!));
        Assert.All(golden.Items.Where(i => i.Type == GoldenItem.Unanswerable), i => Assert.NotEmpty(i.Absent!));
        Assert.Contains(golden.Items, i => i.Filters?.DocTypes is ["Insurance"] && i.Filters.Tags is ["home"]);
    }

    public static string FindGoldenSet()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "samples", "eval", "golden.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("samples/eval/golden.json not found above " + AppContext.BaseDirectory);
    }
}

public sealed class AnswerJudgeTests
{
    private readonly FakeChatModel _model = new();

    private AnswerJudge Create() => new(_model, TimeProvider.System, NullLogger<AnswerJudge>.Instance, timeoutSeconds: 5);

    private static readonly (string, string)[] Sources = [("lease.md", "The monthly rent is 1,450 euro excluding utilities, due on the first day of each month.")];

    [Theory]
    [InlineData("{\"faithful\": true, \"correct\": true, \"reason\": \"matches\"}", true, true)]
    [InlineData("Sure!\n{\"Faithful\": false, \"Correct\": false, \"reason\": \"invented 1,500\"}\n", false, false)]
    [InlineData("{\"faithful\": \"true\", \"correct\": \"false\"}", true, false)]
    public void TryParse_accepts_json_alone_or_embedded(string raw, bool faithful, bool correct)
    {
        Assert.True(AnswerJudge.TryParse(raw, out var f, out var c, out _));
        Assert.Equal(faithful, f);
        Assert.Equal(correct, c);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("looks faithful")]
    [InlineData("{\"faithful\": true}")]
    [InlineData("{\"faithful\": \"yes\", \"correct\": true}")]
    [InlineData("{not json}")]
    public void TryParse_rejects_incomplete_or_unreadable_output(string? raw) =>
        Assert.False(AnswerJudge.TryParse(raw, out _, out _, out _));

    [Fact]
    public async Task Judge_returns_the_verdict_at_temperature_zero_with_facts_and_sources()
    {
        _model.Answer = _ => "{\"faithful\": true, \"correct\": false, \"reason\": \"answers the wrong question\"}";

        var verdict = await Create().JudgeAsync("When is the rent due?", ["due on the first day of each month"], "The rent is 1,450 euro [1].", Sources);

        Assert.True(verdict.Faithful);
        Assert.False(verdict.Correct);
        Assert.Equal("answers the wrong question", verdict.Reason);
        Assert.Equal(0d, Assert.Single(_model.Temperatures));
        var prompt = Assert.Single(_model.Calls);
        Assert.Contains("You grade an answer", prompt[0].Content);
        Assert.Contains("Reference facts:\n- due on the first day of each month", prompt[1].Content);
        Assert.Contains("Cited passages:\n\n[1] lease.md", prompt[1].Content);
    }

    [Fact]
    public async Task Judge_is_undecided_when_the_model_fails_or_answers_garbage()
    {
        _model.FailWith = new InvalidOperationException("down");
        Assert.Equal(JudgeVerdict.Undecided, await Create().JudgeAsync("q?", ["f"], "a [1]", Sources));

        _model.FailWith = null;
        _model.Answer = _ => "I think it is correct.";
        var verdict = await Create().JudgeAsync("q?", ["f"], "a [1]", Sources);
        Assert.Null(verdict.Faithful);
        Assert.Null(verdict.Correct);
    }

    [Fact]
    public void Source_text_is_capped_at_the_character_budget()
    {
        var message = AnswerJudge.BuildUserMessage("q?", ["f"], "a", [("big.md", new string('x', AnswerJudge.MaxSourceCharacters + 500))]);

        Assert.Contains("x".PadLeft(100, 'x'), message, StringComparison.Ordinal);
        Assert.True(message.Length < AnswerJudge.MaxSourceCharacters + 400);
    }
}
