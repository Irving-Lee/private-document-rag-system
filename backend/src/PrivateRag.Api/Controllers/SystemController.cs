using Microsoft.AspNetCore.Mvc;
using PrivateRag.Application.Embeddings;
using PrivateRag.Application.SystemStatus;

namespace PrivateRag.Api.Controllers;

[ApiController]
[Route("api/system")]
public sealed class SystemController : ControllerBase
{
    private readonly IDatabaseStatusService _databaseStatusService;
    private readonly IEmbeddingStatusService _embeddingStatusService;

    public SystemController(IDatabaseStatusService databaseStatusService, IEmbeddingStatusService embeddingStatusService)
    {
        _databaseStatusService = databaseStatusService;
        _embeddingStatusService = embeddingStatusService;
    }

    [HttpGet("database-status")]
    public async Task<ActionResult<DatabaseStatusResult>> GetDatabaseStatus(CancellationToken cancellationToken)
    {
        var result = await _databaseStatusService.GetStatusAsync(cancellationToken);
        return Ok(result);
    }

    /// <summary>Embedding configuration and a live provider probe. Never includes the API key.</summary>
    [HttpGet("embedding-status")]
    [ProducesResponseType(typeof(EmbeddingStatusDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<EmbeddingStatusDto>> GetEmbeddingStatus(CancellationToken cancellationToken)
    {
        var result = await _embeddingStatusService.GetStatusAsync(cancellationToken);
        return Ok(result);
    }
}
