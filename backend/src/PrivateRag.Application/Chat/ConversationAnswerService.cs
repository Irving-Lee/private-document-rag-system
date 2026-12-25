namespace PrivateRag.Application.Chat;

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Privacy;
using PrivateRag.Application.Search;
using PrivateRag.Domain.Entities;

/// <summary>Answers follow-up questions with conversation history (ADR-0011).</summary>
public interface IConversationAnswerService
{
    /// <summary>Throws <see cref="ConversationNotFoundException"/>, <see cref="ConversationFullException"/>, <see cref="SearchValidationException"/>, <see cref="ChatUnavailableException"/>.</summary>
    Task<ConversationAnswerDto> AskAsync(Guid conversationId, AnswerRequest request, CancellationToken cancellationToken = default);

    /// <summary><c>Meta</c>, then <c>Delta</c> pieces, then <c>Done</c> (or an exception / <c>Error</c>).</summary>
    IAsyncEnumerable<ConversationStreamEvent> StreamAsync(Guid conversationId, AnswerRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// One turn of a conversation: load the history, rewrite a follow-up into a standalone search
/// query (fallback when that fails), search (Phase 5), answer from the new passages with the
/// history as context (Phase 6 verification), then store both messages.
/// </summary>
public sealed class ConversationAnswerService : IConversationAnswerService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly IConversationStore _store;
    private readonly ISearchService _search;
    private readonly IQueryRewriter _rewriter;
    private readonly IChatModel? _model;
    private readonly ChatOptions _options;
    private readonly IQueryAuditLog? _audit;
    private readonly TimeProvider _time;
    private readonly ILogger<ConversationAnswerService> _logger;

    public ConversationAnswerService(
        IConversationStore store,
        ISearchService search,
        IQueryRewriter rewriter,
        IEnumerable<IChatModel> models,
        ChatOptions options,
        TimeProvider time,
        ILogger<ConversationAnswerService> logger,
        IQueryAuditLog? audit = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(rewriter);
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _store = store;
        _search = search;
        _rewriter = rewriter;
        _model = models.SingleOrDefault();
        _options = options;
        _time = time;
        _logger = logger;
        _audit = audit;
    }

    public async Task<ConversationAnswerDto> AskAsync(Guid conversationId, AnswerRequest request, CancellationToken cancellationToken = default)
    {
        var turn = await PrepareAsync(conversationId, request, cancellationToken);
        var model = turn.Model;

        var stopwatch = Stopwatch.StartNew();
        string answer = string.Empty;
        if (turn.HasEvidence)
        {
            try
            {
                answer = await model.CompleteAsync(turn.Messages, cancellationToken);
            }
            catch (ChatUnavailableException)
            {
                throw;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ChatUnavailableException("The answer model returned an unusable response.", exception);
            }
        }

        return await CompleteAsync(turn, answer, stopwatch, cancellationToken);
    }

    public async IAsyncEnumerable<ConversationStreamEvent> StreamAsync(
        Guid conversationId,
        AnswerRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var turn = await PrepareAsync(conversationId, request, cancellationToken);
        yield return new ConversationStreamEvent.Meta(turn.Rewrite.Query, turn.Rewrite.Rewritten, turn.Rewrite.Fallback);

        var stopwatch = Stopwatch.StartNew();
        var answer = new StringBuilder();

        if (turn.HasEvidence)
        {
            await using var pieces = turn.Model.StreamAsync(turn.Messages, cancellationToken).GetAsyncEnumerator(cancellationToken);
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
                yield return new ConversationStreamEvent.Delta(piece);
            }
        }

        yield return new ConversationStreamEvent.Done(await CompleteAsync(turn, answer.ToString(), stopwatch, cancellationToken));
    }

    private async Task<Turn> PrepareAsync(Guid conversationId, AnswerRequest request, CancellationToken cancellationToken)
    {
        var conversation = await _store.GetAsync(conversationId, cancellationToken)
            ?? throw new ConversationNotFoundException(conversationId);

        if (conversation.Messages.Count >= _options.MaxMessagesPerConversation)
        {
            throw new ConversationFullException(_options.MaxMessagesPerConversation);
        }

        var (question, top) = AnswerService.ValidateRequest(request, _options);
        var model = _options.Enabled && _model is not null
            ? _model
            : throw new ChatUnavailableException(AnswerService.DisabledMessage);

        // The history the model sees (bounded), and the previous query search used.
        var history = PromptBuilder.HistoryMessages(
            conversation.Messages.Select(ToChatMessage).ToList(),
            _options.HistoryMessages,
            _options.MaxHistoryCharacters);
        var rewriteHistory = PromptBuilder.HistoryMessages(
            conversation.Messages.Select(ToChatMessage).ToList(),
            _options.RewriteHistoryMessages,
            _options.MaxHistoryCharacters);
        // A model outside this machine gets no earlier turns: they may quote Restricted documents (ADR-0015).
        // Without history the rewriter searches with the question as typed.
        if (!PrivacyPolicy.AnswersAreLocal(_options))
        {
            rewriteHistory = [];
        }

        var previousSearchQuery = conversation.Messages.LastOrDefault(m => m.IsUser) is { } last
            ? last.SearchQuery ?? last.Content
            : null;

        var rewrite = await _rewriter.RewriteAsync(rewriteHistory, previousSearchQuery, question, cancellationToken);

        var searchRequest = new SearchRequest(rewrite.Query, top, request.DocTypes, request.Tags, request.DocumentDateFrom, request.DocumentDateTo);
        var search = await _search.SearchAsync(searchRequest, cancellationToken);
        var (results, notice) = AnswerService.ApplyRestrictedPolicy(search.Results, search.Notice, _options);
        var sources = PromptBuilder.SelectContext(results, _options.MaxContextCharacters);
        var evidence = AnswerService.HasEvidence(sources, _options);

        var messages = new List<ChatMessage> { ChatMessage.System(PromptBuilder.SystemPrompt) };
        messages.AddRange(history);
        messages.Add(sources.Count == 0
            ? ChatMessage.User($"Question: {question}\n\nSources: none.")
            : ChatMessage.User(PromptBuilder.BuildUserMessage(question, sources)));

        // Same notice rules as the stateless service (Phase 12): no sources, too-weak passages, or the search notice.
        var effectiveNotice = sources.Count == 0
            ? notice == PrivacyPolicy.RestrictedSourcesNotice ? notice : AnswerService.NoResultsNotice
            : evidence ? notice : AnswerService.NoEvidenceNotice;

        return new Turn(conversation, model, rewrite, question, searchRequest, search.Mode, effectiveNotice,
            sources, messages, evidence, AnswerService.TopSimilarity(results));
    }

    private async Task<ConversationAnswerDto> CompleteAsync(Turn turn, string rawAnswer, Stopwatch stopwatch, CancellationToken cancellationToken)
    {
        var (text, cited, found) = turn.HasEvidence
            ? PromptBuilder.ProcessAnswer(rawAnswer, turn.Sources)
            : (turn.Sources.Count == 0 ? PromptBuilder.NotFoundAnswer : AnswerService.NoEvidenceAnswer, (IReadOnlyList<AnswerSourceDto>)[], false);
        stopwatch.Stop();
        await WriteAuditAsync(turn, found, cancellationToken);
        var now = _time.GetUtcNow();
        var position = turn.Conversation.Messages.Count + 1;

        var question = new PendingMessage(position, ConversationRoles.User, turn.Question, now, turn.Rewrite.Query);
        var answer = new PendingMessage(position + 1, ConversationRoles.Assistant, text, now, null,
            found, turn.Model.ModelId, stopwatch.ElapsedMilliseconds, JsonSerializer.Serialize(cited, Json));

        var questionId = Guid.NewGuid();
        var answerId = Guid.NewGuid();
        var stored = await _store.AppendTurnAsync(
            turn.Conversation.Id,
            turn.Question,
            question.ToEntity(questionId, turn.Conversation.Id),
            answer.ToEntity(answerId, turn.Conversation.Id),
            cancellationToken);
        if (!stored)
        {
            throw new ConversationNotFoundException(turn.Conversation.Id);
        }

        _logger.LogInformation(
            "Conversation turn ({SearchMode}): history={History}, rewritten={Rewritten}, fallback={Fallback}, found={Found}, {SourceCount} source(s) in {TookMs} ms",
            turn.SearchMode, turn.Conversation.Messages.Count, turn.Rewrite.Rewritten, turn.Rewrite.Fallback, found, cited.Count, stopwatch.ElapsedMilliseconds);

        return new ConversationAnswerDto(
            turn.Conversation.Id,
            turn.Conversation.Messages.Count == 0 ? TitleFor(turn.Question) : turn.Conversation.Title,
            AnswerService.ResolveNotice(turn.Notice, found),
            question.ToDto(questionId, []),
            answer.ToDto(answerId, cited),
            PrivacyPolicy.AnswersAreLocal(_options),
            AnswerService.Confidence(found, turn.TopSimilarity, _options));
    }

    /// <summary>FR-8: the conversation id, the question as typed and the context sent to the model. Failures are logged only.</summary>
    private async Task WriteAuditAsync(Turn turn, bool found, CancellationToken cancellationToken)
    {
        if (_audit is null)
        {
            return;
        }

        try
        {
            await _audit.WriteAsync(
                AuditEntryFactory.Create(
                    turn.Conversation.Id, turn.Question.Trim(), turn.SearchRequest, turn.Sources, turn.SearchMode,
                    turn.Model, _options, found, _time.GetUtcNow()),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Could not write the query audit record");
        }
    }

    public static string TitleFor(string question) => new Conversation(Guid.NewGuid(), question, DateTimeOffset.UnixEpoch).Title;

    private static ChatMessage ToChatMessage(ConversationMessage message) =>
        new(message.Role, message.Content);

    private sealed record Turn(
        Conversation Conversation,
        IChatModel Model,
        RewriteResult Rewrite,
        string Question,
        SearchRequest SearchRequest,
        string SearchMode,
        string? Notice,
        IReadOnlyList<PromptSource> Sources,
        IReadOnlyList<ChatMessage> Messages,
        bool HasEvidence,
        double? TopSimilarity);

    /// <summary>Assembles a message DTO before it is stored (ids are assigned on insert).</summary>
    private sealed record PendingMessage(
        int Position,
        string Role,
        string Content,
        DateTimeOffset CreatedAt,
        string? SearchQuery,
        bool Found = false,
        string? Model = null,
        long? TookMs = null,
        string SourcesJson = "[]")
    {
        public ConversationMessage ToEntity(Guid id, Guid conversationId) =>
            new(id, conversationId, Position, Role, Content, CreatedAt, SearchQuery, Found, Model, TookMs, SourcesJson);

        public ConversationMessageDto ToDto(Guid id, IReadOnlyList<AnswerSourceDto> sources) =>
            new(id, Role, Content, SearchQuery, Found, Model, TookMs, CreatedAt, sources, AnswerAdvice.For(sources.Select(s => s.DocType)));
    }
}
