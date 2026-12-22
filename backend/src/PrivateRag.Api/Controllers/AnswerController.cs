namespace PrivateRag.Api.Controllers;

using Microsoft.AspNetCore.Mvc;
using PrivateRag.Api.Errors;
using PrivateRag.Application.Chat;

/// <summary>Answers with citations (Phase 6, ADR-0010).</summary>
[ApiController]
[Route("api/ask")]
public sealed class AnswerController : ControllerBase
{
    private readonly IAnswerService _answerService;
    private readonly ILogger<AnswerController> _logger;

    public AnswerController(IAnswerService answerService, ILogger<AnswerController> logger)
    {
        _answerService = answerService;
        _logger = logger;
    }

    /// <summary>The whole answer at once. 400 for bad input, 503 when the model is off or down.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(AnswerResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<AnswerResponseDto>> Ask([FromBody] AnswerRequest request, CancellationToken cancellationToken)
    {
        var response = await _answerService.AskAsync(request, cancellationToken);
        Log(response, request);
        return Ok(response);
    }

    /// <summary>
    /// Server-sent events: <c>delta</c> (text pieces), then <c>done</c> (the full
    /// <see cref="AnswerResponseDto"/>), or <c>error</c>. Errors before the first byte (bad input,
    /// model off or unreachable) keep their 400/503 ProblemDetails status.
    /// </summary>
    [HttpPost("stream")]
    [Produces("text/event-stream")]
    public async Task Stream([FromBody] AnswerRequest request, CancellationToken cancellationToken)
    {
        var started = false;
        try
        {
            await foreach (var streamEvent in _answerService.StreamAsync(request, cancellationToken))
            {
                if (!started)
                {
                    SseWriter.Start(Response);
                    started = true;
                }

                switch (streamEvent)
                {
                    case AnswerStreamEvent.Delta delta:
                        await SseWriter.WriteEventAsync(Response, "delta", new { text = delta.Text }, cancellationToken);
                        break;
                    case AnswerStreamEvent.Done done:
                        await SseWriter.WriteEventAsync(Response, "done", done.Response, cancellationToken);
                        Log(done.Response, request);
                        break;
                    case AnswerStreamEvent.Error error:
                        await SseWriter.WriteEventAsync(Response, "error", new { detail = error.Message }, cancellationToken);
                        break;
                }
            }
        }
        catch (ChatUnavailableException exception) when (!started)
        {
            await SseWriter.WriteProblemAsync(Response, StatusCodes.Status503ServiceUnavailable, "Answer model unavailable", exception.Message);
        }
        catch (Application.Search.SearchValidationException exception) when (!started)
        {
            await SseWriter.WriteProblemAsync(Response, StatusCodes.Status400BadRequest, "Validation failed", exception.Message);
        }
        catch (ChatUnavailableException exception)
        {
            _logger.LogWarning("Answer stream failed: {Message}", exception.Message);
            await SseWriter.WriteEventAsync(Response, "error", new { detail = exception.Message }, cancellationToken);
        }
    }

    private void Log(AnswerResponseDto response, AnswerRequest? request) =>
        // No question, prompt, context or answer text in logs (ADR-0010, D6).
        _logger.LogInformation(
            "Answer ({SearchMode}): found={Found}, {SourceCount} source(s) in {TookMs} ms, model {Model}, top {Top}",
            response.SearchMode, response.Found, response.Sources.Count, response.TookMs, response.Model, request?.Top ?? 0);
}
