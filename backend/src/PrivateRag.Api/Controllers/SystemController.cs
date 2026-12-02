using Microsoft.AspNetCore.Mvc;
using PrivateRag.Application.SystemStatus;

namespace PrivateRag.Api.Controllers;

[ApiController]
[Route("api/system")]
public sealed class SystemController : ControllerBase
{
    private readonly IDatabaseStatusService _databaseStatusService;

    public SystemController(IDatabaseStatusService databaseStatusService)
    {
        _databaseStatusService = databaseStatusService;
    }

    [HttpGet("database-status")]
    public async Task<ActionResult<DatabaseStatusResult>> GetDatabaseStatus(CancellationToken cancellationToken)
    {
        var result = await _databaseStatusService.GetStatusAsync(cancellationToken);
        return Ok(result);
    }
}
