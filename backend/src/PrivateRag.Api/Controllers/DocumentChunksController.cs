namespace PrivateRag.Api.Controllers;

using Microsoft.AspNetCore.Mvc;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Documents;

[ApiController]
[Route("api/documents/{documentId:guid}/chunks")]
public sealed class DocumentChunksController : ControllerBase
{
    private const int DefaultPageSize = 100;
    private const int MaxPageSize = 500;

    private readonly IDocumentChunkQueryService _chunkQueryService;

    public DocumentChunksController(IDocumentChunkQueryService chunkQueryService)
    {
        _chunkQueryService = chunkQueryService;
    }

    /// <summary>Returns chunks in document order, paged with skip/take.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResultDto<DocumentChunkDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PagedResultDto<DocumentChunkDto>>> GetChunks(
        Guid documentId,
        [FromQuery] int skip = 0,
        [FromQuery] int take = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        skip = Math.Max(0, skip);
        take = Math.Clamp(take, 1, MaxPageSize);

        var chunks = await _chunkQueryService.GetChunksAsync(documentId, skip, take, cancellationToken);

        return chunks is null ? NotFound() : Ok(chunks);
    }
}
