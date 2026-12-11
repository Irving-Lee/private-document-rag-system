using Microsoft.AspNetCore.Mvc;
using PrivateRag.Application.Abstractions;

namespace PrivateRag.Api.Controllers;

[ApiController]
[Route("api/documents/{documentId:guid}/chunks")]
public sealed class DocumentChunksController : ControllerBase
{
    private readonly IDocumentChunkingService _documentChunkingService;

    public DocumentChunksController(IDocumentChunkingService documentChunkingService)
    {
        _documentChunkingService = documentChunkingService;
    }

    [HttpGet]
    public async Task<IActionResult> GetChunks(
        Guid documentId,
        CancellationToken cancellationToken)
    {
        var chunks = await _documentChunkingService.GetChunksAsync(
            documentId,
            cancellationToken);

        if (chunks is null)
        {
            return NotFound();
        }

        return Ok(chunks);
    }

    [HttpPost("rebuild")]
    public async Task<IActionResult> RebuildChunks(
        Guid documentId,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _documentChunkingService.RebuildChunksAsync(
                documentId,
                cancellationToken);

            return Ok(result);
        }
        catch (InvalidOperationException exception)
        {
            if (exception.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
            {
                return NotFound(new { error = exception.Message });
            }

            return BadRequest(new { error = exception.Message });
        }
    }
}
