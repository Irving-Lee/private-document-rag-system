namespace PrivateRag.Api.Controllers;

using System.Net;
using Microsoft.AspNetCore.Mvc;
using PrivateRag.Application.Embeddings;

/// <summary>
/// Local maintenance endpoints (work item 5.5). They are restricted to loopback callers because
/// Vault has no authentication yet; if it ever runs behind a reverse proxy, add authentication
/// before exposing this route (a proxy makes every caller look local).
/// </summary>
[ApiController]
[Route("api/admin/embeddings")]
public sealed class AdminEmbeddingsController : ControllerBase
{
    private readonly IEmbeddingReembedService _reembedService;

    public AdminEmbeddingsController(IEmbeddingReembedService reembedService)
    {
        _reembedService = reembedService;
    }

    /// <summary>Reindexes every Ready or Failed document so all chunks get vectors from the current model.</summary>
    [HttpPost("reindex")]
    [ProducesResponseType(typeof(ReembedResultDto), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ReembedResultDto>> ReindexAll(CancellationToken cancellationToken)
    {
        var remote = HttpContext.Connection.RemoteIpAddress;
        if (remote is null || !IPAddress.IsLoopback(remote))
        {
            return Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "Bulk re-embedding is only allowed from the local machine.");
        }

        var result = await _reembedService.RequestReembedAllAsync(cancellationToken);
        return Accepted(result);
    }
}
