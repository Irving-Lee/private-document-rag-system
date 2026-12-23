namespace PrivateRag.Application.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Search;
using PrivateRag.Domain.Entities;
using PrivateRag.TestSupport;

/// <summary>Phase 7 (ADR-0011): query rewriting, fallback, history window and conversation turns.</summary>
public sealed class QueryRewriterTests
{
    [Theory]
    [InlineData("When is the monthly rent due?", "When is the monthly rent due?")]
    [InlineData("Standalone question: When is the rent due?", "When is the rent due?")]
    [InlineData("\n\n  **\"When is the rent due?\"**  \nBecause...", "When is the rent due?")]
    [InlineData("- Question: When is the rent due?", "When is the rent due?")]
    public void Clean_keeps_only_the_question_line(string raw, string expected) =>
        Assert.Equal(expected, QueryRewriter.Clean(raw));

    [Fact]
    public void Reject_accepts_a_real_standalone_question() =>
        Assert.Null(QueryRewriter.Reject("When is the monthly rent due for the lease?", "And when is it due?"));

    [Theory]
    [InlineData("")]
    [InlineData("And when is it due")]
    [InlineData("The rent is due on the first [1].")]
    [InlineData("I could not find an answer to this question in your documents.")]
    public void Reject_refuses_empty_echo_citations_and_not_found(string candidate) =>
        Assert.NotNull(QueryRewriter.Reject(candidate, "And when is it due?"));

    [Fact]
    public void Reject_refuses_output_that_drops_a_number()
    {
        Assert.Equal("dropped '12.3'", QueryRewriter.Reject("What does the subletting clause say?", "What about clause 12.3?"));
        Assert.Null(QueryRewriter.Reject("What does clause 12.3 about subletting say?", "What about clause 12.3?"));
    }

    [Fact]
    public void Reject_refuses_too_long_output()
    {
        Assert.NotNull(QueryRewriter.Reject(string.Join(' ', Enumerable.Repeat("rent", 31)), "rent?"));
        Assert.NotNull(QueryRewriter.Reject(new string('a', 201), "a?"));
    }

    [Fact]
    public void Fallback_joins_the_follow_up_and_the_previous_query()
    {
        Assert.Equal(
            "And when is it due? monthly rent in the lease agreement",
            QueryRewriter.BuildFallback("monthly rent in the lease agreement", "And when is it due?"));
    }

    [Fact]
    public void Fallback_caps_the_previous_query_at_a_word_boundary()
    {
        var previous = string.Join(' ', Enumerable.Repeat("rentword", 30)); // 239 chars

        var fallback = QueryRewriter.BuildFallback(previous, "and when is it due?");

        Assert.True(fallback.Length <= 500);
        Assert.StartsWith("and when is it due? rentword", fallback);
        Assert.True(fallback.Length - "and when is it due? ".Length <= 100);
    }

    [Fact]
    public void Fallback_is_the_follow_up_alone_without_previous_query_or_when_it_is_a_prefix()
    {
        Assert.Equal("What is the rent?", QueryRewriter.BuildFallback(null, "What is the rent?"));
        Assert.Equal("What is the rent and pets?", QueryRewriter.BuildFallback("What is the rent?", "What is the rent and pets?"));
    }

    [Fact]
    public void StripMarkers_removes_citation_numbers()
    {
        Assert.Equal("The rent is 2,400 euro.", QueryRewriter.StripMarkers("The rent is 2,400 euro [1][ 2 ]."));
    }
}

public sealed class LlmQueryRewriterTests
{
    private readonly FakeChatModel _model = new();

    private static IReadOnlyList<ChatMessage> LeaseHistory() =>
    [
        new(ChatRoles.User, "What is the monthly rent?"),
        new(ChatRoles.Assistant, "The monthly rent is 1,450 euro [1]."),
    ];

    private LlmQueryRewriter Create(Action<ChatOptions>? configure = null)
    {
        var options = new ChatOptions { Enabled = true };
        configure?.Invoke(options);
        return new LlmQueryRewriter(_model, options, NullLogger<LlmQueryRewriter>.Instance, TimeProvider.System);
    }

    [Fact]
    public async Task First_turn_is_not_rewritten_and_does_not_call_the_model()
    {
        var result = await Create().RewriteAsync([], null, "What is the rent?");

        Assert.Equal(RewriteResult.AsIs("What is the rent?"), result);
        Assert.Equal(0, _model.CallCount);
    }

    [Fact]
    public async Task Rewriting_can_be_disabled()
    {
        var result = await Create(o => o.RewriteFollowUps = false).RewriteAsync(LeaseHistory(), "What is the rent?", "And when?");

        Assert.False(result.Rewritten);
        Assert.False(result.Fallback);
        Assert.Equal(0, _model.CallCount);
    }

    [Fact]
    public async Task Valid_rewrite_is_used_and_the_call_uses_temperature_zero()
    {
        _model.Answer = _ => "\"When is the monthly rent due?\"";

        var result = await Create().RewriteAsync(LeaseHistory(), "What is the monthly rent?", "And when is it due?");

        Assert.Equal(new RewriteResult("When is the monthly rent due?", true, false), result);
        Assert.Equal(0d, Assert.Single(_model.Temperatures));
        var prompt = Assert.Single(_model.Calls);
        Assert.Contains("rewrite a follow-up", prompt[0].Content);
        Assert.Contains("assistant: The monthly rent is 1,450 euro", prompt[1].Content); // markers stripped
        Assert.EndsWith("Last message: And when is it due?\n\nStandalone question:", prompt[1].Content);
    }

    [Fact]
    public async Task Echoed_follow_up_falls_back()
    {
        _model.Answer = _ => "And when is it due?";

        var result = await Create().RewriteAsync(LeaseHistory(), "monthly rent lease", "And when is it due?");

        Assert.False(result.Rewritten);
        Assert.True(result.Fallback);
        Assert.Equal("And when is it due? monthly rent lease", result.Query);
    }

    [Theory]
    [InlineData("")]
    [InlineData("I could not find an answer to this question in your documents.")]
    [InlineData("The rent is 1,450 euro [1].")]
    public async Task Unusable_output_falls_back(string output)
    {
        _model.Answer = _ => output;

        var result = await Create().RewriteAsync(LeaseHistory(), "rent", "And when?");

        Assert.Equal(new RewriteResult("And when? rent", false, true), result);
    }

    [Fact]
    public async Task Model_failure_falls_back()
    {
        _model.FailWith = new ChatUnavailableException("Ollama is unreachable at http://localhost:11434.");

        var result = await Create().RewriteAsync(LeaseHistory(), "rent", "And when?");

        Assert.True(result.Fallback);
        Assert.Equal("And when? rent", result.Query);
    }

    [Fact]
    public async Task Timeout_falls_back()
    {
        _model.Delay = TimeSpan.FromSeconds(10);
        _model.Answer = _ => "When is the rent due?";

        var result = await Create(o => o.RewriteTimeoutSeconds = 1).RewriteAsync(LeaseHistory(), "rent", "And when?");

        Assert.True(result.Fallback);
        Assert.Equal("And when? rent", result.Query);
    }

    [Fact]
    public async Task User_cancellation_is_not_treated_as_a_failure()
    {
        _model.Delay = TimeSpan.FromSeconds(10);
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(200);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create().RewriteAsync(LeaseHistory(), "rent", "And when?", cts.Token));
    }
}

public sealed class HistoryMessagesTests
{
    [Fact]
    public void History_keeps_the_last_messages_without_old_citation_numbers()
    {
        var history = new List<ChatMessage>
        {
            new(ChatRoles.User, "q1"), new(ChatRoles.Assistant, "a1 [1]"),
            new(ChatRoles.User, "q2"), new(ChatRoles.Assistant, "a2 [1]"),
            new(ChatRoles.User, "q3"), new(ChatRoles.Assistant, "a3 [2]"),
        };

        var result = PromptBuilder.HistoryMessages(history, maxMessages: 3, maxCharacters: 4000);

        Assert.Equal(["a2", "q3", "a3"], result.Select(m => m.Content));
        Assert.Equal(ChatRoles.Assistant, result[0].Role);
    }

    [Fact]
    public void History_drops_oldest_messages_over_the_character_budget()
    {
        var history = Enumerable.Range(0, 4).Select(i => new ChatMessage(ChatRoles.User, new string('x', 300))).ToList();

        var result = PromptBuilder.HistoryMessages(history, maxMessages: 6, maxCharacters: 700);

        Assert.Equal(2, result.Count);
    }
}

public sealed class ConversationAnswerServiceTests
{
    private readonly FakeConversationStore _store = new();
    private readonly FakeSearchService _search = new();
    private readonly FakeQueryRewriter _rewriter = new();
    private readonly FakeChatModel _model = new();

    private static SearchResultItemDto Lease() =>
        PromptBuilderTests.Result("lease.md", "Clause 2. Rent\nMonthly rent is 1,450 euro excluding utilities, due on the first.");

    private ConversationAnswerService Create(Action<ChatOptions>? configure = null, bool withModel = true)
    {
        var options = new ChatOptions { Enabled = true };
        configure?.Invoke(options);
        return new ConversationAnswerService(
            _store, _search, _rewriter, withModel ? [_model] : [], options, TimeProvider.System, NullLogger<ConversationAnswerService>.Instance);
    }

    [Fact]
    public async Task First_turn_sets_the_title_stores_both_messages_and_cites()
    {
        _search.Response = new SearchResponseDto("hybrid", null, 3, [Lease()]);
        _model.Answer = _ => "The monthly rent is 1,450 euro excluding utilities [1].";
        var conversation = await _store.CreateAsync("New conversation");

        var result = await Create().AskAsync(conversation.Id, new AnswerRequest("What is the monthly rent?"));

        Assert.Equal("What is the monthly rent?", result.Title);
        Assert.Equal(ConversationRoles.User, result.Question.Role);
        Assert.Equal("What is the monthly rent?", result.Question.SearchQuery);
        Assert.True(result.Answer.Found);
        Assert.Equal("lease.md", Assert.Single(result.Answer.Sources).DocumentName);
        Assert.NotEqual(Guid.Empty, result.Answer.Id);
        Assert.Null(Assert.Single(_rewriter.Calls).PreviousSearchQuery); // rewriter asked with no previous query
        Assert.Equal(2, conversation.Messages.Count);
        Assert.Contains("\"documentName\":\"lease.md\"", conversation.Messages[1].SourcesJson);

        // Answer prompt: system + current question with the numbered source (no history on turn 1).
        var prompt = _model.Calls.Last();
        Assert.Equal(2, prompt.Count);
        Assert.Contains("[1] lease.md", prompt[1].Content);
    }

    [Fact]
    public async Task Follow_up_searches_with_the_rewritten_query_and_gets_the_history()
    {
        _search.Response = new SearchResponseDto("hybrid", null, 3, [Lease()]);
        _model.Answer = prompt => prompt[1].Content.Contains("Sources: none") ? PromptBuilder.NotFoundAnswer : "Rent is due on the first [1].";
        var service = Create();
        var conversation = await _store.CreateAsync("New conversation");

        await service.AskAsync(conversation.Id, new AnswerRequest("What is the monthly rent?"));
        _rewriter.Result = (_, previous, _) =>
        {
            Assert.Equal("What is the monthly rent?", previous);
            return new RewriteResult("When is the monthly rent due?", true, false);
        };
        var second = await service.AskAsync(conversation.Id, new AnswerRequest("And when is it due?"));

        Assert.Equal("When is the monthly rent due?", second.Question.SearchQuery);
        Assert.Equal("When is the monthly rent due?", _search.Requests.Last().Query);
        Assert.Equal("And when is it due?", conversation.Messages[2].Content);

        // History: earlier user question and answer, without the old [n] markers.
        var prompt = _model.Calls.Last();
        Assert.Equal(4, prompt.Count);
        Assert.Equal(ChatRoles.System, prompt[0].Role);
        Assert.Equal("What is the monthly rent?", prompt[1].Content);
        Assert.Equal("Rent is due on the first.", prompt[2].Content);
        Assert.Contains("Question: And when is it due?", prompt[3].Content);
        Assert.Equal(4, conversation.Messages.Count);
    }

    [Fact]
    public async Task Remote_model_gets_no_history_no_rewrite_history_and_no_restricted_sources()
    {
        _search.Response = new SearchResponseDto("hybrid", null, 2,
            [PromptBuilderTests.Result("letter.md", "The cardiologist advises no heavy lifting.", "Examination", 1, "Medical"), Lease()]);
        _model.Answer = prompt => prompt[1].Content.Contains("Sources: none") ? PromptBuilder.NotFoundAnswer : "Rent is due on the first [1].";
        var service = Create(o => o.Endpoint = "http://10.0.0.5:11434");
        var conversation = await _store.CreateAsync("New conversation");

        await service.AskAsync(conversation.Id, new AnswerRequest("What is the monthly rent?"));
        var second = await service.AskAsync(conversation.Id, new AnswerRequest("And when is it due?"));

        Assert.False(second.ProcessedLocally);
        Assert.Equal(PrivateRag.Application.Privacy.PrivacyPolicy.RestrictedSourcesNotice, second.Notice);
        Assert.Equal("lease.md", Assert.Single(second.Answer.Sources).DocumentName);
        Assert.Empty(_rewriter.Calls[1].History);
        Assert.Equal("And when is it due?", _search.Requests.Last().Query);

        // Earlier turns answered remotely never cited restricted sources, so the history carries none;
        // the restricted passage is in no prompt at all.
        Assert.Equal(4, _model.Calls[^1].Count);
        Assert.All(_model.Calls, call => Assert.DoesNotContain("cardiologist", string.Concat(call.Select(m => m.Content))));
    }

    [Fact]
    public async Task Remote_model_is_not_called_when_only_restricted_documents_match()
    {
        _search.Response = new SearchResponseDto("hybrid", null, 1,
            [PromptBuilderTests.Result("letter.md", "The cardiologist advises no heavy lifting.", "Examination", 1, "Medical")]);
        var service = Create(o => o.Endpoint = "https://llm.example.com");
        var conversation = await _store.CreateAsync("New conversation");

        var result = await service.AskAsync(conversation.Id, new AnswerRequest("What did the cardiologist advise?"));

        Assert.False(result.Answer.Found);
        Assert.Empty(result.Answer.Sources);
        Assert.Equal(PromptBuilder.NotFoundAnswer, result.Answer.Content);
        Assert.Equal(PrivateRag.Application.Privacy.PrivacyPolicy.RestrictedSourcesNotice, result.Notice);
        Assert.Equal(0, _model.CallCount);
        Assert.Equal(2, conversation.Messages.Count);
    }

    [Fact]
    public async Task Rewriter_history_is_bounded()
    {
        _search.Response = new SearchResponseDto("hybrid", null, 1, [Lease()]);
        _model.Answer = _ => "ok [1]";
        var service = Create(o => o.RewriteHistoryMessages = 2);
        var conversation = await _store.CreateAsync("New chat");

        await service.AskAsync(conversation.Id, new AnswerRequest("What is the rent?"));
        await service.AskAsync(conversation.Id, new AnswerRequest("And when is it due?"));

        Assert.Equal(2, _rewriter.Calls[^1].History.Count);
    }

    [Fact]
    public async Task Stream_sends_meta_then_deltas_then_done_and_stores_the_turn()
    {
        _search.Response = new SearchResponseDto("hybrid", null, 1, [Lease()]);
        _model.Answer = _ => "Rent is due on the first [1].";
        var conversation = await _store.CreateAsync("New chat");

        var events = new List<ConversationStreamEvent>();
        await foreach (var streamEvent in Create().StreamAsync(conversation.Id, new AnswerRequest("When is rent due?")))
        {
            events.Add(streamEvent);
        }

        var meta = Assert.IsType<ConversationStreamEvent.Meta>(events[0]);
        Assert.Equal("When is rent due?", meta.SearchQuery);
        Assert.False(meta.Rewritten);
        var done = Assert.IsType<ConversationStreamEvent.Done>(events[^1]);
        Assert.Equal(done.Response.Answer.Content, string.Concat(events.OfType<ConversationStreamEvent.Delta>().Select(d => d.Text)));
        Assert.Single(done.Response.Answer.Sources);
        Assert.Equal(2, conversation.Messages.Count);
    }

    [Fact]
    public async Task No_results_is_stored_as_not_found_without_calling_the_answer_model()
    {
        _search.Response = new SearchResponseDto("hybrid", null, 1, []);
        var conversation = await _store.CreateAsync("New chat");

        var result = await Create().AskAsync(conversation.Id, new AnswerRequest("What is the Wi-Fi password?"));

        Assert.False(result.Answer.Found);
        Assert.Equal(AnswerService.NoResultsNotice, result.Notice);
        Assert.Empty(result.Answer.Sources);
        Assert.Equal(0, _model.CallCount);
        Assert.Equal(PromptBuilder.NotFoundAnswer, conversation.Messages[1].Content);
    }

    [Fact]
    public async Task Unknown_conversation_is_not_found()
    {
        await Assert.ThrowsAsync<ConversationNotFoundException>(() => Create().AskAsync(Guid.NewGuid(), new AnswerRequest("rent?")));
    }

    [Fact]
    public async Task Full_conversation_is_refused_before_searching()
    {
        var conversation = _store.Seed(10);

        await Assert.ThrowsAsync<ConversationFullException>(() => Create(o => o.MaxMessagesPerConversation = 10).AskAsync(conversation.Id, new AnswerRequest("rent?")));
        Assert.Empty(_search.Requests);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task Empty_question_is_rejected(string? question)
    {
        var conversation = await _store.CreateAsync("New chat");

        await Assert.ThrowsAsync<SearchValidationException>(() => Create().AskAsync(conversation.Id, new AnswerRequest(question)));
    }

    [Fact]
    public async Task Disabled_answering_is_unavailable()
    {
        var conversation = await _store.CreateAsync("New chat");

        await Assert.ThrowsAsync<ChatUnavailableException>(() => Create(o => o.Enabled = false).AskAsync(conversation.Id, new AnswerRequest("rent?")));
    }
}

public sealed class ConversationEntityTests
{
    [Fact]
    public void Title_is_single_line_and_at_most_80_characters()
    {
        var conversation = new Conversation(Guid.NewGuid(), "  What is\n  the   rent " + new string('x', 100), DateTimeOffset.UtcNow);

        Assert.StartsWith("What is the rent xxx", conversation.Title);
        Assert.Equal(80, conversation.Title.Length);
        Assert.DoesNotContain('\n', conversation.Title);
    }
}
