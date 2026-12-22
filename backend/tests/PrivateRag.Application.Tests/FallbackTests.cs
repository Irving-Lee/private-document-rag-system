namespace PrivateRag.Application.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Search;
using PrivateRag.TestSupport;

/// <summary>
/// Fallback query of ADR-0011 (D3): edge cases of <see cref="QueryRewriter.BuildFallback"/> that the
/// conversation tests do not cover. The main paths (echo, bad output, model down, timeout,
/// cancellation) are in <c>QueryRewriterTests</c> and <c>LlmQueryRewriterTests</c>.
/// </summary>
public sealed class FallbackQueryTests
{
    [Fact]
    public void Fallback_collapses_line_breaks_and_repeated_spaces_in_the_previous_query()
    {
        // Search takes one line; a query with "\n" would split the keywords.
        var fallback = QueryRewriter.BuildFallback("  monthly \n rent\t\t lease agreement  ", "  And when is it due?  ");

        Assert.Equal("And when is it due? monthly rent lease agreement", fallback);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\t ")]
    public void Fallback_is_the_trimmed_follow_up_without_a_usable_previous_query(string? previous) =>
        Assert.Equal("And when is it due?", QueryRewriter.BuildFallback(previous, "  And when is it due?  "));

    [Fact]
    public void Fallback_keeps_numbers_and_clause_references_from_the_follow_up()
    {
        var fallback = QueryRewriter.BuildFallback("subletting rules in the lease agreement", "What about clause 12.3?");

        Assert.Equal("What about clause 12.3? subletting rules in the lease agreement", fallback);
    }

    [Fact]
    public void Fallback_prefix_check_ignores_case_and_punctuation()
    {
        // The follow-up repeats the previous query ("Whats" vs "What's"): no need to append it again.
        Assert.Equal("Whats the rent and are pets allowed?", QueryRewriter.BuildFallback("What's the rent?", "Whats the rent and are pets allowed?"));
    }

    [Fact]
    public void Fallback_hard_cuts_a_previous_query_that_has_no_spaces()
    {
        var previous = new string('x', 300);

        var fallback = QueryRewriter.BuildFallback(previous, "and when is it due?");

        Assert.Equal("and when is it due? " + new string('x', 100), fallback);
    }

    [Fact]
    public void Fallback_gives_the_previous_query_only_the_room_the_follow_up_leaves()
    {
        var follow = string.Join(' ', Enumerable.Repeat("word", 92)); // 459 characters
        var previous = string.Join(' ', Enumerable.Repeat("rent", 30)); // 149 characters, would fit the 100 cap

        var fallback = QueryRewriter.BuildFallback(previous, follow);

        Assert.True(fallback.Length <= QueryRewriter.SearchMaxQueryLength);
        Assert.StartsWith(follow + " ", fallback);
        Assert.True(fallback.Length - follow.Length - 1 < QueryRewriter.FallbackPreviousCap); // tighter than the normal cap
        Assert.EndsWith("rent", fallback); // cut at a word boundary, not inside "rent"
    }

    [Fact]
    public void Fallback_is_the_follow_up_alone_when_it_leaves_too_little_room()
    {
        var follow = string.Join(' ', Enumerable.Repeat("word", 98)); // 489 characters, room = 10 < 20

        var fallback = QueryRewriter.BuildFallback("monthly rent lease", follow);

        Assert.Equal(follow, fallback); // no "monthly" tail that would only add noise
    }

    [Fact]
    public void Fallback_caps_an_over_long_follow_up()
    {
        var follow = string.Join(' ', Enumerable.Repeat("word", 150)); // 749 characters

        var fallback = QueryRewriter.BuildFallback("rent", follow);

        Assert.True(fallback.Length is >= 499 and <= QueryRewriter.SearchMaxQueryLength);
        Assert.Equal(follow[..QueryRewriter.SearchMaxQueryLength].TrimEnd(), fallback); // hard cut, no trailing space
    }

    [Fact]
    public void Fallback_always_stays_within_the_search_limit_and_has_no_blank_edges()
    {
        var previousQueries = new[] { null, "", "rent", new string('y', 120), string.Join(' ', Enumerable.Repeat("lease", 60)) };
        var followUps = new[] { "it?", "And when is it due?", string.Join(' ', Enumerable.Repeat("word", 70)), new string('z', 520) };

        foreach (var previous in previousQueries)
        {
            foreach (var follow in followUps)
            {
                var fallback = QueryRewriter.BuildFallback(previous, follow);

                Assert.False(string.IsNullOrWhiteSpace(fallback));
                Assert.True(fallback.Length <= QueryRewriter.SearchMaxQueryLength, $"{fallback.Length} characters");
                Assert.Equal(fallback.Trim(), fallback);
                Assert.DoesNotContain("  ", fallback);
                Assert.DoesNotContain('\n', fallback);
            }
        }
    }

    [Fact]
    public void Fallback_keeps_previous_words_whole_when_the_cut_falls_inside_a_word()
    {
        // 58 characters of whole words, then a 60-character word: the 100-character cut ends inside it.
        var previous = "rent subletting pets notice deposit termination conditions " + new string('q', 60);
        Assert.True(previous.Length > 100);

        var fallback = QueryRewriter.BuildFallback(previous, "and when is it due?");

        // The partial long word is dropped rather than kept as a broken "qqq..." keyword.
        Assert.Equal("and when is it due? rent subletting pets notice deposit termination conditions", fallback);
    }
}

/// <summary>More ways the LLM rewrite falls back (ADR-0011, D3): every failure except user cancellation.</summary>
public sealed class LlmQueryRewriterFallbackTests
{
    private readonly FakeChatModel _model = new();

    private static IReadOnlyList<ChatMessage> History(params string[] contents) =>
        contents.Select((content, index) => new ChatMessage(index % 2 == 0 ? ChatRoles.User : ChatRoles.Assistant, content)).ToList();

    private LlmQueryRewriter Create(Action<ChatOptions>? configure = null)
    {
        var options = new ChatOptions { Enabled = true };
        configure?.Invoke(options);
        return new LlmQueryRewriter(_model, options, NullLogger<LlmQueryRewriter>.Instance, TimeProvider.System);
    }

    [Fact]
    public async Task Unexpected_exception_falls_back_instead_of_failing_the_turn()
    {
        _model.FailWith = new InvalidOperationException("Unexpected response shape.");

        var result = await Create().RewriteAsync(History("What is the rent?", "1,450 euro."), "rent", "And when?");

        Assert.Equal(new RewriteResult("And when? rent", false, true), result);
    }

    [Fact]
    public async Task A_follow_up_cancelled_before_the_call_is_not_rewritten()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Create().RewriteAsync(History("What is the rent?"), "rent", "And when?", cts.Token));
        Assert.Equal(0, _model.CallCount);
    }

    [Fact]
    public async Task Dropped_clause_number_falls_back()
    {
        _model.Answer = _ => "What does the subletting clause say?";

        var result = await Create().RewriteAsync(History("What is the lease about?", "Subletting rules."), "subletting", "What about clause 12.3?");

        Assert.False(result.Rewritten);
        Assert.True(result.Fallback);
        Assert.Equal("What about clause 12.3? subletting", result.Query);
    }

    [Fact]
    public async Task Output_with_only_a_label_falls_back()
    {
        _model.Answer = _ => "Standalone question:";

        var result = await Create().RewriteAsync(History("What is the rent?"), "rent", "And when?");

        Assert.Equal(new RewriteResult("And when? rent", false, true), result);
    }

    [Fact]
    public async Task Only_the_last_rewrite_history_messages_are_sent()
    {
        _model.Answer = _ => "When is the monthly rent due?";
        var history = History("q1 old", "a1 old", "q2", "a2", "q3", "And when is it due?");

        await Create(o => o.RewriteHistoryMessages = 4).RewriteAsync(history, "rent", "And when is it due?");

        var prompt = Assert.Single(_model.Calls);
        var text = prompt[1].Content;
        Assert.DoesNotContain("q1 old", text);
        Assert.DoesNotContain("a1 old", text);
        Assert.StartsWith("Earlier conversation:\nuser: q2\nassistant: a2\nuser: q3\nassistant: And when is it due?", text);
    }

    [Fact]
    public async Task Fallback_query_from_a_noisy_previous_query_is_one_line()
    {
        _model.FailWith = new ChatUnavailableException("down");

        var result = await Create().RewriteAsync(History("What is the rent?"), "monthly rent\nlease agreement", "And when is it due?");

        Assert.True(result.Fallback);
        Assert.Equal("And when is it due? monthly rent lease agreement", result.Query);
    }

    [Fact]
    public async Task Explanation_after_the_question_line_is_dropped()
    {
        _model.Answer = _ => "Standalone question: When is the monthly rent due?\n\nThis question asks about the due date of the rent.";

        var result = await Create().RewriteAsync(History("What is the rent?", "1,450 euro."), "rent", "And when is it due?");

        Assert.Equal(new RewriteResult("When is the monthly rent due?", true, false), result);
    }
}

/// <summary>The turn uses the fallback query for search and records it on the user message.</summary>
public sealed class ConversationFallbackTests
{
    private readonly FakeConversationStore _store = new();
    private readonly FakeSearchService _search = new();
    private readonly FakeQueryRewriter _rewriter = new();
    private readonly FakeChatModel _model = new();

    [Fact]
    public async Task Turn_searches_with_the_fallback_query_and_records_it()
    {
        _search.Response = new SearchResponseDto("hybrid", null, 3,
            [PromptBuilderTests.Result("lease.md", "Clause 2. Rent\nMonthly rent is 1,450 euro, due on the first.")]);
        _model.Answer = _ => "The rent is due on the first [1].";
        var service = new ConversationAnswerService(
            _store, _search, _rewriter, [_model], new ChatOptions { Enabled = true }, TimeProvider.System, NullLogger<ConversationAnswerService>.Instance);
        var conversation = await _store.CreateAsync("New chat");

        await service.AskAsync(conversation.Id, new AnswerRequest("What is the monthly rent?"));
        _rewriter.Result = (_, _, _) => new RewriteResult("And when is it due? What is the monthly rent?", false, true);

        var second = await service.AskAsync(conversation.Id, new AnswerRequest("And when is it due?"));

        Assert.Equal("And when is it due? What is the monthly rent?", _search.Requests.Last().Query);
        Assert.Equal("And when is it due? What is the monthly rent?", second.Question.SearchQuery);
        Assert.Equal("And when is it due?", second.Question.Content);
        Assert.True(second.Answer.Found);
    }

    [Fact]
    public async Task Stream_meta_reports_the_fallback()
    {
        _search.Response = new SearchResponseDto("hybrid", null, 3,
            [PromptBuilderTests.Result("lease.md", "Clause 2. Rent\nMonthly rent is 1,450 euro, due on the first.")]);
        _model.Answer = _ => "The rent is due on the first [1].";
        var service = new ConversationAnswerService(
            _store, _search, _rewriter, [_model], new ChatOptions { Enabled = true }, TimeProvider.System, NullLogger<ConversationAnswerService>.Instance);
        var conversation = await _store.CreateAsync("New chat");
        await service.AskAsync(conversation.Id, new AnswerRequest("What is the monthly rent?"));
        _rewriter.Result = (_, _, _) => new RewriteResult("And when is it due? What is the monthly rent?", false, true);

        var events = new List<ConversationStreamEvent>();
        await foreach (var item in service.StreamAsync(conversation.Id, new AnswerRequest("And when is it due?")))
        {
            events.Add(item);
        }

        var meta = Assert.IsType<ConversationStreamEvent.Meta>(events[0]);
        Assert.Equal("And when is it due? What is the monthly rent?", meta.SearchQuery);
        Assert.False(meta.Rewritten);
        Assert.True(meta.Fallback);
        Assert.IsType<ConversationStreamEvent.Done>(events[^1]);
    }
}
