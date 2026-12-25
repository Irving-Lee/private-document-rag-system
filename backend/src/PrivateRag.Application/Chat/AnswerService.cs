namespace PrivateRag.Application.Chat;

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Logging;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Privacy;
using PrivateRag.Application.Search;

/// <summary>Answers a question from the user's documents with verified citations (ADR-0010).</summary>
public interface IAnswerService
{
    /// <summary>Throws <see cref="SearchValidationException"/> for bad input and <see cref="ChatUnavailableException"/> when the model is off or down.</summary>
    Task<AnswerResponseDto> AskAsync(AnswerRequest request, CancellationToken cancellationToken = default);

    /// <summary>Streams the answer pieces, then one <see cref="AnswerStreamEvent.Done"/> (or <see cref="AnswerStreamEvent.Error"/>).</summary>
    IAsyncEnumerable<AnswerStreamEvent> StreamAsync(AnswerRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Retrieval-augmented answering: hybrid search (Phase 5) picks the context, the local model
/// writes a short answer that must cite <c>[n]</c> markers, and only real citations survive.
/// When no chunk matches, the model is not called and the answer is "not found".
/// </summary>
public sealed class AnswerService : IAnswerService
{
    public const string DisabledMessage =
        "Answer generation is disabled. Set Chat:Enabled=true and pull the model (for example ollama pull qwen2.5:7b-instruct).";

    public const string NoResultsNotice = "No matching documents were found.";

    /// <summary>
    /// Phase 12: passages below <see cref="ChatOptions.MinEvidenceSimilarity"/> mean the model is not called;
    /// with no passages at all the answer stays <see cref="PromptBuilder.NotFoundAnswer"/>.
    /// </summary>
    public const string NoEvidenceAnswer = "No relevant passages were found in your documents for this question.";
    public const string NoEvidenceNotice = "The closest passages were too weak to answer from, so the model was not asked.";

    public const string HighConfidence = "high";
    public const string MediumConfidence = "medium";
    public const string LowConfidence = "low";
    public const string NoConfidence = "none";

    private readonly ISearchService _search;
    private readonly IChatModel? _model;
    private readonly ChatOptions _options;
    private readonly IQueryAuditLog? _audit;
    private readonly ILogger<AnswerService>? _logger;

    public AnswerService(
        ISearchService search,
        IEnumerable<IChatModel> models,
        ChatOptions options,
        IQueryAuditLog? audit = null,
        ILogger<AnswerService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(options);
        _search = search;
        _model = models.SingleOrDefault();
        _options = options;
        _audit = audit;
        _logger = logger;
    }

    public bool IsEnabled => _options.Enabled && _model is not null;

    public async Task<AnswerResponseDto> AskAsync(AnswerRequest request, CancellationToken cancellationToken = default)
    {
        var prepared = await PrepareAsync(request, cancellationToken);
        var searchRequest = prepared.Request;
        var sources = prepared.Sources;
        var searchMode = prepared.SearchMode;
        var model = RequireModel();

        var stopwatch = Stopwatch.StartNew();
        string answer = string.Empty;
        try
        {
            // No matching or strong enough passage: do not spend local model time (same as streaming).
            if (HasEvidence(sources, _options))
            {
                answer = await model.CompleteAsync(BuildMessages(searchRequest.Query!, sources), cancellationToken);
            }
        }
        catch (ChatUnavailableException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new ChatUnavailableException("The answer model returned an unusable response.", exception);
        }

        var response = Finish(answer, prepared, model.ModelId, stopwatch, PrivacyPolicy.AnswersAreLocal(_options));
        await WriteAuditAsync(request.Question!, searchRequest, sources, searchMode, model, response.Found, cancellationToken);
        return response;
    }

    public async IAsyncEnumerable<AnswerStreamEvent> StreamAsync(
        AnswerRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var prepared = await PrepareAsync(request, cancellationToken);
        var searchRequest = prepared.Request;
        var sources = prepared.Sources;
        var searchMode = prepared.SearchMode;
        var model = RequireModel();
        var stopwatch = Stopwatch.StartNew();
        var answer = new StringBuilder();

        if (HasEvidence(sources, _options))
        {
            await using var pieces = model.StreamAsync(BuildMessages(searchRequest.Query!, sources), cancellationToken).GetAsyncEnumerator(cancellationToken);
            while (true)
            {
                string? piece;
                try
                {
                    if (!await pieces.MoveNextAsync())
                    {
                        break;
                    }

                    piece = pieces.Current;
                }
                catch (ChatUnavailableException)
                {
                    throw;
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new ChatUnavailableException("The answer model stopped responding.", exception) { IsTransient = true };
                }

                answer.Append(piece);
                yield return new AnswerStreamEvent.Delta(piece);
            }
        }

        var response = Finish(answer.ToString(), prepared, model.ModelId, stopwatch, PrivacyPolicy.AnswersAreLocal(_options));
        await WriteAuditAsync(request.Question!, searchRequest, sources, searchMode, model, response.Found, cancellationToken);
        yield return new AnswerStreamEvent.Done(response);
    }

    /// <summary>Shared by the stateless and the conversation service: question and top limits.</summary>
    public static (string Question, int Top) ValidateRequest(AnswerRequest? request, ChatOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (request is null || string.IsNullOrWhiteSpace(request.Question))
        {
            throw new SearchValidationException("The question is required.");
        }

        var top = request.Top ?? options.ContextTop;
        if (top < 1 || top > options.ContextTop)
        {
            throw new SearchValidationException($"top must be between 1 and {options.ContextTop}.");
        }

        return (request.Question.Trim(), top);
    }

    private async Task<Prepared> PrepareAsync(
        AnswerRequest request,
        CancellationToken cancellationToken)
    {
        var (question, top) = ValidateRequest(request, _options);
        RequireModel();

        var searchRequest = new SearchRequest(question, top, request.DocTypes, request.Tags, request.DocumentDateFrom, request.DocumentDateTo);
        var search = await _search.SearchAsync(searchRequest, cancellationToken);
        var (results, notice) = ApplyRestrictedPolicy(search.Results, search.Notice, _options);
        var sources = PromptBuilder.SelectContext(results, _options.MaxContextCharacters);
        var evidence = HasEvidence(sources, _options);
        // No sources at all keeps the restricted explanation (ADR-0015) or "no matching documents";
        // sources below the similarity threshold get the "too weak" explanation.
        var effectiveNotice = sources.Count == 0
            ? notice == PrivacyPolicy.RestrictedSourcesNotice ? notice : NoResultsNotice
            : evidence ? notice : NoEvidenceNotice;
        return new Prepared(searchRequest, search.Mode, sources, TopSimilarity(results), evidence, effectiveNotice);
    }

    /// <summary>Search outcome for one question, shared by the stateless and the conversation service.</summary>
    public sealed record Prepared(
        SearchRequest Request,
        string SearchMode,
        IReadOnlyList<PromptSource> Sources,
        double? TopSimilarity,
        bool HasEvidence,
        string? Notice);

    /// <summary>Cosine similarity of the best vector hit (1 - pgvector distance); null in keyword-only mode.</summary>
    public static double? TopSimilarity(IReadOnlyList<SearchResultItemDto> results) =>
        results.Count > 0 && results[0].VectorDistance is { } distance ? Math.Round(1 - distance, 4) : null;

    /// <summary>
    /// Phase 12 (Vault spec §7.1 evidence check): no sources, or a best vector hit below
    /// <see cref="ChatOptions.MinEvidenceSimilarity"/> (when set), means "no evidence": the model is not called.
    /// Keyword-only results have no similarity and are accepted.
    /// </summary>
    public static bool HasEvidence(IReadOnlyList<PromptSource> sources, ChatOptions options)
    {
        if (sources.Count == 0)
        {
            return false;
        }

        if (options.MinEvidenceSimilarity <= 0 || sources[0].Result.VectorDistance is not { } distance)
        {
            return true;
        }

        return 1 - distance >= options.MinEvidenceSimilarity;
    }

    /// <summary>Deterministic confidence from signals Vault already has (Phase 12, ADR-0016).</summary>
    public static string Confidence(bool found, double? topSimilarity, ChatOptions options)
    {
        if (!found)
        {
            return NoConfidence;
        }

        if (topSimilarity is not { } similarity)
        {
            return MediumConfidence;
        }

        if (similarity >= options.HighConfidenceSimilarity)
        {
            return HighConfidence;
        }

        return similarity >= options.MediumConfidenceSimilarity ? MediumConfidence : LowConfidence;
    }

    /// <summary>
    /// ADR-0015: Restricted documents (Medical, Tax) stay on this machine, so when the answer model
    /// is not local their passages are removed before the prompt (and the audit record) are built.
    /// </summary>
    public static (IReadOnlyList<SearchResultItemDto> Results, string? Notice) ApplyRestrictedPolicy(
        IReadOnlyList<SearchResultItemDto> results,
        string? searchNotice,
        ChatOptions options)
    {
        ArgumentNullException.ThrowIfNull(results);

        var allowed = results.Where(result => PrivacyPolicy.MayAnswerFrom(result.DocType, options)).ToList();
        return allowed.Count == results.Count ? (results, searchNotice) : (allowed, PrivacyPolicy.RestrictedSourcesNotice);
    }

    /// <summary>
    /// "Not found" normally becomes "no matching documents"; any specific notice (restricted documents,
    /// too-weak passages) explains more and is kept (Phase 12).
    /// </summary>
    public static string? ResolveNotice(string? notice, bool found) =>
        found || notice is not null ? notice : NoResultsNotice;

    /// <summary>FR-8: records which chunks went to which model. An audit failure is logged, never shown to the user.</summary>
    private async Task WriteAuditAsync(
        string question,
        SearchRequest searchRequest,
        IReadOnlyList<PromptSource> sources,
        string searchMode,
        IChatModel model,
        bool found,
        CancellationToken cancellationToken)
    {
        if (_audit is null)
        {
            return;
        }

        try
        {
            await _audit.WriteAsync(
                AuditEntryFactory.Create(null, question.Trim(), searchRequest, sources, searchMode, model, _options, found, DateTimeOffset.UtcNow),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger?.LogWarning(exception, "Could not write the query audit record");
        }
    }

    private IChatModel RequireModel()
    {
        if (!_options.Enabled)
        {
            throw new ChatUnavailableException(DisabledMessage);
        }

        return _model ?? throw new ChatUnavailableException(DisabledMessage);
    }

    private static List<ChatMessage> BuildMessages(string question, IReadOnlyList<PromptSource> sources) =>
    [
        ChatMessage.System(PromptBuilder.SystemPrompt),
        ChatMessage.User(sources.Count == 0 ? $"Question: {question}\n\nSources: none." : PromptBuilder.BuildUserMessage(question, sources))
    ];

    private AnswerResponseDto Finish(
        string answer,
        Prepared prepared,
        string modelId,
        Stopwatch stopwatch,
        bool processedLocally)
    {
        var (text, cited, found) = prepared.HasEvidence
            ? PromptBuilder.ProcessAnswer(answer, prepared.Sources)
            : (prepared.Sources.Count == 0 ? PromptBuilder.NotFoundAnswer : NoEvidenceAnswer, (IReadOnlyList<AnswerSourceDto>)[], false);
        stopwatch.Stop();
        return new AnswerResponseDto(text, found, ResolveNotice(prepared.Notice, found), prepared.SearchMode, modelId,
            stopwatch.ElapsedMilliseconds, cited, processedLocally,
            Confidence(found, prepared.TopSimilarity, _options), AnswerAdvice.For(cited.Select(c => c.DocType)));
    }
}
