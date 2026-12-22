namespace PrivateRag.Api.Errors;

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using PrivateRag.Application.Documents;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Search;

/// <summary>
/// Turns expected <see cref="DocumentException"/>s into 400/404/409
/// ProblemDetails responses. Everything else becomes a generic 500 so internal
/// details and stack traces never reach the client.
/// </summary>
public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly IProblemDetailsService _problemDetailsService;
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(
        IProblemDetailsService problemDetailsService,
        ILogger<GlobalExceptionHandler> logger)
    {
        _problemDetailsService = problemDetailsService;
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var (status, title, detail) = exception switch
        {
            DocumentValidationException e => (StatusCodes.Status400BadRequest, "Validation failed", e.Message),
            DocumentNotFoundException e => (StatusCodes.Status404NotFound, "Not found", e.Message),
            DocumentConflictException e => (StatusCodes.Status409Conflict, "Conflict", e.Message),
            SearchValidationException e => (StatusCodes.Status400BadRequest, "Validation failed", e.Message),
            ChatUnavailableException e => (StatusCodes.Status503ServiceUnavailable, "Answer model unavailable", e.Message),
            ConversationNotFoundException e => (StatusCodes.Status404NotFound, "Conversation not found", e.Message),
            ConversationFullException e => (StatusCodes.Status409Conflict, "Conversation is full", e.Message),
            BadHttpRequestException e => (e.StatusCode, "Bad request", "The request could not be read."),
            OperationCanceledException when httpContext.RequestAborted.IsCancellationRequested
                => (StatusCodes.Status499ClientClosedRequest, "Request cancelled", "The client closed the connection."),
            _ => (StatusCodes.Status500InternalServerError, "Unexpected error", "The request could not be processed.")
        };

        if (status >= StatusCodes.Status500InternalServerError)
        {
            _logger.LogError(exception, "Unhandled exception for {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            _logger.LogInformation(
                "Handled {ExceptionType} for {Method} {Path}: {Message}",
                exception.GetType().Name,
                httpContext.Request.Method,
                httpContext.Request.Path,
                exception.Message);
        }

        httpContext.Response.StatusCode = status;

        return await _problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Title = title,
                Detail = detail
            }
        });
    }
}
