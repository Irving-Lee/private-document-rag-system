namespace PrivateRag.Api.Controllers;

using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using PrivateRag.Application.Chat;

/// <summary>Answers with citations (Phase 6, ADR-0010).</summary>
[ApiController]
[Route("api/ask")]
public sealed class AnswerController : ControllerBase
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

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
                    Response.StatusCode = StatusCodes.Status200OK;
                    Response.ContentType = "text/event-stream";
                    Response.Headers.CacheControl = "no-cache";
                    Response.Headers["X-Accel-Buffering"] = "no";
                    started = true;
                }

                switch (streamEvent)
                {
                    case AnswerStreamEvent.Delta delta:
                        await WriteEventAsync("delta", new { text = delta.Text }, cancellationToken);
                        break;
                    case AnswerStreamEvent.Done done:
                        await WriteEventAsync("done", done.Response, cancellationToken);
                        Log(done.Response, request);
                        break;
                    case AnswerStreamEvent.Error error:
                        await WriteEventAsync("error", new { detail = error.Message }, cancellationToken);
                        break;
                }
            }
        }
        catch (ChatUnavailableException exception) when (!started)
        {
            await WriteProblemAsync(StatusCodes.Status503ServiceUnavailable, "Answer model unavailable", exception.Message);
        }
        catch (Application.Search.SearchValidationException exception) when (!started)
        {
            await WriteProblemAsync(StatusCodes.Status400BadRequest, "Validation failed", exception.Message);
        }
        catch (ChatUnavailableException exception)
        {
            _logger.LogWarning("Answer stream failed: {Message}", exception.Message);
            await WriteEventAsync("error", new { detail = exception.Message }, cancellationToken);
        }
    }

    private void Log(AnswerResponseDto response, AnswerRequest? request) =>
        // No question, prompt, context or answer text in logs (ADR-0010, D6).
        _logger.LogInformation(
            "Answer ({SearchMode}): found={Found}, {SourceCount} source(s) in {TookMs} ms, model {Model}, top {Top}",
            response.SearchMode, response.Found, response.Sources.Count, response.TookMs, response.Model, request?.Top ?? 0);

    private async Task WriteEventAsync(string name, object payload, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(payload, Json);
        await Response.WriteAsync($"event: {name}\ndata: {json}\n\n", cancellationToken);
        await Response.Body.FlushAsync(cancellationToken);
    }

    private async Task WriteProblemAsync(int status, string title, string detail)
    {
        Response.StatusCode = status;
        Response.ContentType = "application/problem+json";
        var json = JsonSerializer.Serialize(new { type = "about:blank", title, status, detail }, Json);
        await Response.WriteAsync(json);
    }
}
