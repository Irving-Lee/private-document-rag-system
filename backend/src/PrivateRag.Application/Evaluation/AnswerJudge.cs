namespace PrivateRag.Application.Evaluation;

using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PrivateRag.Application.Chat;

/// <summary>Judge outcome. <c>null</c> means the judge could not decide (model down, unreadable output).</summary>
/// <param name="Faithful">Every claim in the answer is supported by the cited passages.</param>
/// <param name="Correct">The answer agrees with the reference facts.</param>
/// <param name="Reason">Short explanation (never contains the answer itself in logs; only stored in results).</param>
public sealed record JudgeVerdict(bool? Faithful, bool? Correct, string? Reason)
{
    public static readonly JudgeVerdict Undecided = new(null, null, "judge unavailable");
}

/// <summary>
/// Grades an answer with the local model (ADR-0012, D4): temperature 0, strict JSON, own timeout.
/// Any failure returns <see cref="JudgeVerdict.Undecided"/>; the harness never counts an undecided item as passed.
/// </summary>
public sealed class AnswerJudge
{
    public const int MaxSourceCharacters = 6000;

    public static readonly string SystemPrompt =
        "You grade an answer from a private document question-answering system. You get the question, the reference facts, " +
        "the answer and the passages it cites. Rules:\n" +
        "1. faithful = true only if every factual claim in the answer is supported by the cited passages. " +
        "Missing information is not a problem; extra claims that the passages do not support are.\n" +
        "2. correct = true only if the answer agrees with the reference facts and answers the question.\n" +
        "3. A refusal is correct only if the reference facts do not answer the question; otherwise a refusal is incorrect.\n" +
        "4. Do not use outside knowledge.\n" +
        "Reply with only this JSON and nothing else: {\"faithful\": true or false, \"correct\": true or false, \"reason\": \"max 25 words\"}";

    private readonly IChatModel _model;
    private readonly TimeProvider _time;
    private readonly ILogger<AnswerJudge> _logger;
    private readonly int _timeoutSeconds;

    public AnswerJudge(IChatModel model, TimeProvider time, ILogger<AnswerJudge> logger, int timeoutSeconds = 120)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _model = model;
        _time = time;
        _logger = logger;
        _timeoutSeconds = timeoutSeconds;
    }

    public async Task<JudgeVerdict> JudgeAsync(
        string question,
        IReadOnlyList<string> referenceFacts,
        string answer,
        IReadOnlyList<(string DocumentName, string Text)> citedSources,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        ArgumentNullException.ThrowIfNull(referenceFacts);
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(citedSources);

        string raw;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(_timeoutSeconds), _time);
            raw = await _model.CompleteAsync([ChatMessage.System(SystemPrompt), ChatMessage.User(BuildUserMessage(question, referenceFacts, answer, citedSources))], timeout.Token, temperature: 0);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Answer judge failed ({Reason}).", exception is OperationCanceledException ? "timeout" : exception.GetType().Name);
            return JudgeVerdict.Undecided;
        }

        if (TryParse(raw, out var faithful, out var correct, out var reason))
        {
            return new JudgeVerdict(faithful, correct, reason);
        }

        _logger.LogWarning("Answer judge returned unusable output.");
        return JudgeVerdict.Undecided;
    }

    public static string BuildUserMessage(
        string question,
        IReadOnlyList<string> referenceFacts,
        string answer,
        IReadOnlyList<(string DocumentName, string Text)> citedSources)
    {
        var builder = new StringBuilder("Question: ").Append(question.Trim()).Append("\n\nReference facts:\n");
        foreach (var fact in referenceFacts)
        {
            builder.Append("- ").Append(fact.Trim()).Append('\n');
        }

        builder.Append("\nAnswer: ").Append(answer.Trim()).Append("\n\nCited passages:\n");
        var budget = MaxSourceCharacters;
        var number = 0;
        foreach (var (documentName, text) in citedSources)
        {
            if (budget <= 0)
            {
                break;
            }

            var body = text.Length <= budget ? text : text[..budget];
            budget -= body.Length;
            builder.Append("\n[").Append(++number).Append("] ").Append(documentName).Append('\n').Append(body.Trim()).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>Accepts the JSON object alone or embedded in text; both booleans must be present.</summary>
    public static bool TryParse(string? raw, out bool faithful, out bool correct, out string? reason)
    {
        faithful = correct = false;
        reason = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var start = raw.IndexOf('{', StringComparison.Ordinal);
        var end = raw.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return false;
        }

        try
        {
            using var json = JsonDocument.Parse(raw[start..(end + 1)]);
            var root = json.RootElement;
            if (!TryGetBoolean(root, "faithful", out faithful) || !TryGetBoolean(root, "correct", out correct))
            {
                return false;
            }

            reason = root.TryGetProperty("reason", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()?.Trim()
                : null;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryGetBoolean(JsonElement root, string name, out bool value)
    {
        value = false;
        foreach (var property in root.EnumerateObject())
        {
            if (!string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            switch (property.Value.ValueKind)
            {
                case JsonValueKind.True:
                    value = true;
                    return true;
                case JsonValueKind.False:
                    value = false;
                    return true;
                case JsonValueKind.String:
                    return bool.TryParse(property.Value.GetString(), out value);
                default:
                    return false;
            }
        }

        return false;
    }
}
