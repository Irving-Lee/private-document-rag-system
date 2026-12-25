namespace PrivateRag.Application.Evaluation;

using System.Globalization;
using System.Text;
using System.Text.Json;

/// <summary>Filters of a golden item; <c>null</c> lists mean "no filter". The runner always adds the <c>eval</c> tag.</summary>
public sealed record GoldenFilters(
    IReadOnlyList<string>? DocTypes = null,
    IReadOnlyList<string>? Tags = null,
    string? DocumentDateFrom = null,
    string? DocumentDateTo = null);

/// <param name="Evidence">Passages copied from the document; <see cref="Evidence"/>[0] decides retrieval relevance.</param>
/// <param name="Answer">Terms that must appear in a correct answer (<c>a|b</c> = alternatives). Empty = judged only.</param>
/// <summary><paramref name="AlsoDocuments"/>: older versions of the document; answer terms may come from any of them (Phase 12 conflict items).</summary>
public sealed record ExpectedAnswer(string Document, IReadOnlyList<string> Evidence, IReadOnlyList<string> Answer, IReadOnlyList<string>? AlsoDocuments = null);

public sealed record GoldenDocument(string File, string DocType, IReadOnlyList<string> Tags, string DocumentDate);

/// <param name="History">Earlier user questions (first turns of a conversation), oldest first.</param>
public sealed record GoldenHistory(string Question, ExpectedAnswer Expected);

/// <param name="Absent">Terms that must not occur anywhere in the corpus (unanswerable items).</param>
public sealed record GoldenItem(
    string Id,
    string Type,
    string Category,
    string Question,
    GoldenFilters? Filters,
    ExpectedAnswer? Expected,
    IReadOnlyList<string>? Absent,
    IReadOnlyList<GoldenHistory>? History,
    IReadOnlyList<string>? ExpectedRewrite)
{
    public const string Answerable = "answerable";
    public const string Unanswerable = "unanswerable";
    public const string FollowUp = "follow-up";
}

/// <summary>
/// The golden set (<c>samples/eval/golden.json</c>). <see cref="Validate"/> checks it against the
/// document texts so an invented or mistyped expectation can never silently score the system wrong.
/// </summary>
public sealed class GoldenSet
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly HashSet<string> DocumentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Other", "Tax", "Medical", "Insurance", "Lease", "Contract", "Manual",
    };

    public GoldenSet(int version, IReadOnlyList<GoldenDocument> documents, IReadOnlyList<GoldenItem> items)
    {
        Version = version;
        Documents = documents;
        Items = items;
    }

    public int Version { get; }

    public IReadOnlyList<GoldenDocument> Documents { get; }

    public IReadOnlyList<GoldenItem> Items { get; }

    public IEnumerable<GoldenItem> AnsweringItems =>
        Items.Where(item => item.Type is GoldenItem.Answerable or GoldenItem.FollowUp);

    public static GoldenSet Load(string path)
    {
        using var stream = File.OpenRead(path);
        var file = JsonSerializer.Deserialize<GoldenSetFile>(stream, JsonOptions)
            ?? throw new InvalidDataException($"{path} is empty.");
        return new GoldenSet(file.Version, file.Documents, file.Items);
    }

    /// <summary>
    /// Returns every problem: duplicate ids, unknown types or document types, missing documents, evidence
    /// or answer terms not found in the named document, absent terms found in the corpus, filters that
    /// exclude the expected document, rewrite terms never found in the expected document.
    /// </summary>
    /// <param name="documentTexts">Text per file name, as extracted by the system (md/txt read, pdf extracted).</param>
    public IReadOnlyList<string> Validate(IReadOnlyDictionary<string, string> documentTexts)
    {
        ArgumentNullException.ThrowIfNull(documentTexts);
        var errors = new List<string>();
        var byFile = Documents.GroupBy(d => d.File, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        errors.AddRange(byFile.Select(file => $"duplicate document {file}"));

        var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var document in Documents)
        {
            if (!documentTexts.TryGetValue(document.File, out var text))
            {
                errors.Add($"missing document {document.File}");
                continue;
            }

            normalized[document.File] = Normalize(text);
            if (!DocumentTypes.Contains(document.DocType))
            {
                errors.Add($"{document.File}: unknown document type {document.DocType}");
            }

            if (!document.Tags.Contains("eval", StringComparer.OrdinalIgnoreCase))
            {
                errors.Add($"{document.File}: missing the eval tag");
            }

            if (!DateOnly.TryParse(document.DocumentDate, CultureInfo.InvariantCulture, out _))
            {
                errors.Add($"{document.File}: bad document date {document.DocumentDate}");
            }
        }

        var corpus = string.Join(" || ", normalized.Values);
        foreach (var id in Items.GroupBy(i => i.Id).Where(g => g.Count() > 1).Select(g => g.Key))
        {
            errors.Add($"duplicate item id {id}");
        }

        foreach (var item in Items)
        {
            if (item.Type is not (GoldenItem.Answerable or GoldenItem.Unanswerable or GoldenItem.FollowUp))
            {
                errors.Add($"{item.Id}: unknown type {item.Type}");
                continue;
            }

            if (item.Type is GoldenItem.Answerable or GoldenItem.FollowUp)
            {
                CheckExpected(item.Id, item.Expected, string.Empty, item, normalized, errors);
                foreach (var history in item.History ?? [])
                {
                    CheckExpected(item.Id, history.Expected, " history", item, normalized, errors);
                }

                if (item.Type == GoldenItem.FollowUp)
                {
                    if (item.History is null or { Count: 0 })
                    {
                        errors.Add($"{item.Id}: a follow-up needs history");
                    }

                    foreach (var term in item.ExpectedRewrite ?? [])
                    {
                        var document = normalized.GetValueOrDefault(item.Expected?.Document ?? string.Empty) ?? string.Empty;
                        if (!ContainsTerm(document, term))
                        {
                            errors.Add($"{item.Id}: rewrite term {term} never occurs in the expected document");
                        }
                    }
                }
            }

            if (item.Type == GoldenItem.Unanswerable)
            {
                foreach (var term in item.Absent ?? [])
                {
                    if (Normalize(term) is { Length: > 0 } normalizedTerm && corpus.Contains(normalizedTerm, StringComparison.Ordinal))
                    {
                        errors.Add($"{item.Id}: absent term '{term}' occurs in the corpus");
                    }
                }
            }
        }

        return errors;
    }

    private void CheckExpected(
        string id,
        ExpectedAnswer? expected,
        string label,
        GoldenItem item,
        IReadOnlyDictionary<string, string> normalized,
        List<string> errors)
    {
        if (expected is null || expected.Evidence.Count == 0)
        {
            errors.Add($"{id}{label}: expected document and evidence are required");
            return;
        }

        if (!normalized.TryGetValue(expected.Document, out var text))
        {
            errors.Add($"{id}{label}: unknown document {expected.Document}");
            return;
        }

        foreach (var evidence in expected.Evidence)
        {
            if (!text.Contains(Normalize(evidence), StringComparison.Ordinal))
            {
                errors.Add($"{id}{label}: evidence not found in {expected.Document}: '{evidence}'");
            }
        }

        var others = new List<string>();
        foreach (var file in expected.AlsoDocuments ?? [])
        {
            if (normalized.TryGetValue(file, out var otherText))
            {
                others.Add(otherText);
            }
            else
            {
                errors.Add($"{id}{label}: unknown document {file}");
            }
        }

        foreach (var term in expected.Answer)
        {
            if (!ContainsTerm(text, term) && !others.Any(other => ContainsTerm(other, term)))
            {
                errors.Add($"{id}{label}: answer term not found in {expected.Document}: '{term}'");
            }
        }

        var document = Documents.FirstOrDefault(d => string.Equals(d.File, expected.Document, StringComparison.OrdinalIgnoreCase));
        if (document is not null && item.Filters is not null)
        {
            if (item.Filters.DocTypes is { Count: > 0 } types && !types.Contains(document.DocType, StringComparer.OrdinalIgnoreCase))
            {
                errors.Add($"{id}{label}: docType filter excludes {document.File}");
            }

            if (item.Filters.Tags is { Count: > 0 } tags && !tags.All(t => document.Tags.Contains(t, StringComparer.OrdinalIgnoreCase)))
            {
                errors.Add($"{id}{label}: tag filter excludes {document.File}");
            }

            if (item.Filters.DocumentDateFrom is { } from && string.CompareOrdinal(document.DocumentDate, from) < 0)
            {
                errors.Add($"{id}{label}: date-from filter excludes {document.File}");
            }

            if (item.Filters.DocumentDateTo is { } to && string.CompareOrdinal(document.DocumentDate, to) > 0)
            {
                errors.Add($"{id}{label}: date-to filter excludes {document.File}");
            }
        }
    }

    /// <summary>
    /// Matching form: lower case; everything except letters, digits, whitespace, '_' and '@' removed
    /// (so "1,450" = "1450" = "1.450", "60 days'" = "60 days", "dpo@x.test" = "dpo@xtest"); whitespace collapsed.
    /// </summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c) || c is '_' or '@')
            {
                builder.Append(c);
            }
            else if (char.IsWhiteSpace(c))
            {
                builder.Append(' ');
            }
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary><c>"one month|1 month"</c> matches when any alternative occurs in the text.</summary>
    public static bool ContainsTerm(string text, string term) =>
        term.Split('|').Select(Normalize).Any(alt => alt.Length > 0 && text.Contains(alt, StringComparison.Ordinal));

    /// <summary>A retrieved chunk counts as relevant when it comes from the expected document and holds the first evidence passage.</summary>
    public static bool IsRelevant(ExpectedAnswer expected, string documentName, string chunkText) =>
        string.Equals(expected.Document, documentName, StringComparison.OrdinalIgnoreCase)
        && Normalize(chunkText).Contains(Normalize(expected.Evidence[0]), StringComparison.Ordinal);

    private sealed record GoldenSetFile(int Version, List<GoldenDocument> Documents, List<GoldenItem> Items);
}
