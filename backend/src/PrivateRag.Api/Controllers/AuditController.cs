namespace PrivateRag.Api.Controllers;

using Microsoft.AspNetCore.Mvc;
using PrivateRag.Application.Audit;

/// <summary>FR-8: which chunks went to which model, for which question and filters.</summary>
[ApiController]
[Route("api/audit")]
public sealed class AuditController : ControllerBase
{
    public const int MaxTake = 200;

    private readonly IAuditQueryService _auditQueryService;

    public AuditController(IAuditQueryService auditQueryService)
    {
        _auditQueryService = auditQueryService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(AuditPageDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AuditPageDto>> Get(
        [FromQuery] int skip = 0,
        [FromQuery] int take = 50,
        [FromQuery] Guid? documentId = null,
        [FromQuery] bool cloudOnly = false,
        CancellationToken cancellationToken = default)
    {
        if (skip < 0 || take < 1 || take > MaxTake)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid paging",
                detail: $"skip must be 0 or more and take between 1 and {MaxTake}.");
        }

        return Ok(await _auditQueryService.GetAsync(skip, take, documentId, cloudOnly, cancellationToken));
    }
}
