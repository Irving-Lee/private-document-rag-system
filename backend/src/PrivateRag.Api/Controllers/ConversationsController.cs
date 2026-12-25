namespace PrivateRag.Api.Controllers;

using Microsoft.AspNetCore.Mvc;
using PrivateRag.Api.Errors;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Search;

/// <summary>Follow-up conversations (Phase 7, ADR-0011). Content is never logged.</summary>
[ApiController]
[Route("api/conversations")]
public sealed class ConversationsController : ControllerBase
{
    public const string NewConversationTitle = "New conversation";

    private readonly IConversationStore _store;
    private readonly IConversationAnswerService _answers;
    private readonly ILogger<ConversationsController> _logger;

    public ConversationsController(IConversationStore store, IConversationAnswerService answers, ILogger<ConversationsController> logger)
    {
        _store = store;
        _answers = answers;
        _logger = logger;
    }

    /// <summary>A new, empty conversation; the title becomes the first question.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(ConversationSummaryDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<ConversationSummaryDto>> Create(CancellationToken cancellationToken)
    {
        var conversation = await _store.CreateAsync(NewConversationTitle, cancellationToken);
        var summary = new ConversationSummaryDto(conversation.Id, conversation.Title, conversation.CreatedAt, conversation.UpdatedAt, 0);
        return Created($"/api/conversations/{conversation.Id}", summary);
    }

    /// <summary>Most recently updated first.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ConversationSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ConversationSummaryDto>>> List([FromQuery] int take = 50, CancellationToken cancellationToken = default) =>
        Ok(await _store.ListAsync(take, cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ConversationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ConversationDto>> Get(Guid id, CancellationToken cancellationToken)
    {
        var conversation = await _store.GetAsync(id, cancellationToken);
        if (conversation is null)
        {
            return NotFound();
        }

        return Ok(new ConversationDto(
            conversation.Id,
            conversation.Title,
            conversation.CreatedAt,
            conversation.UpdatedAt,
            conversation.Messages.Select(ToDto).ToList()));
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        await _store.DeleteAsync(id, cancellationToken) ? NoContent() : NotFound();

    /// <summary>The whole answer at once. 404 unknown, 409 full, 400 invalid, 503 model off or down.</summary>
    [HttpPost("{id:guid}/ask")]
    [ProducesResponseType(typeof(ConversationAnswerDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<ConversationAnswerDto>> Ask(Guid id, [FromBody] AnswerRequest request, CancellationToken cancellationToken) =>
        Ok(await _answers.AskAsync(id, request, cancellationToken));

    /// <summary>SSE: <c>meta</c> (search query used), <c>delta</c> pieces, then <c>done</c> or <c>error</c>.</summary>
    [HttpPost("{id:guid}/stream")]
    [Produces("text/event-stream")]
    public async Task Stream(Guid id, [FromBody] AnswerRequest request, CancellationToken cancellationToken)
    {
        var started = false;
        try
        {
            await foreach (var streamEvent in _answers.StreamAsync(id, request, cancellationToken))
            {
                if (!started)
                {
                    SseWriter.Start(Response);
                    started = true;
                }

                switch (streamEvent)
                {
                    case ConversationStreamEvent.Meta meta:
                        await SseWriter.WriteEventAsync(Response, "meta", new { searchQuery = meta.SearchQuery, rewritten = meta.Rewritten, fallback = meta.Fallback }, cancellationToken);
                        break;
                    case ConversationStreamEvent.Delta delta:
                        await SseWriter.WriteEventAsync(Response, "delta", new { text = delta.Text }, cancellationToken);
                        break;
                    case ConversationStreamEvent.Done done:
                        await SseWriter.WriteEventAsync(Response, "done", done.Response, cancellationToken);
                        break;
                    case ConversationStreamEvent.Error error:
                        await SseWriter.WriteEventAsync(Response, "error", new { detail = error.Message }, cancellationToken);
                        break;
                }
            }
        }
        catch (Exception exception) when (!started && TryMap(exception, out var status, out var title))
        {
            await SseWriter.WriteProblemAsync(Response, status, title, exception.Message);
        }
        catch (ChatUnavailableException exception) when (started)
        {
            _logger.LogWarning("Conversation stream failed: {Message}", exception.Message);
            await SseWriter.WriteEventAsync(Response, "error", new { detail = exception.Message }, cancellationToken);
        }
    }

    private static bool TryMap(Exception exception, out int status, out string title)
    {
        (status, title) = exception switch
        {
            ConversationNotFoundException => (StatusCodes.Status404NotFound, "Conversation not found"),
            ConversationFullException => (StatusCodes.Status409Conflict, "Conversation is full"),
            SearchValidationException => (StatusCodes.Status400BadRequest, "Validation failed"),
            ChatUnavailableException => (StatusCodes.Status503ServiceUnavailable, "Answer model unavailable"),
            _ => (0, string.Empty),
        };
        return status != 0;
    }

    private static ConversationMessageDto ToDto(Domain.Entities.ConversationMessage message)
    {
        var sources = message.Role == Domain.Entities.ConversationRoles.Assistant
            ? Infrastructure.Chat.PostgresConversationStore.DeserializeSources(message.SourcesJson)
            : (IReadOnlyList<AnswerSourceDto>)[];

        return new(
            message.Id,
            message.Role,
            message.Content,
            message.SearchQuery,
            message.Found,
            message.Model,
            message.TookMs,
            message.CreatedAt,
            sources,
            AnswerAdvice.For(sources.Select(s => s.DocType)));
    }
}
