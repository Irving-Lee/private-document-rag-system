namespace PrivateRag.Api.Controllers;

using System.Net;
using Microsoft.AspNetCore.Mvc;
using PrivateRag.Application.SystemStatus;

/// <summary>
/// Local maintenance endpoints for encryption and storage (M4, FR-7). Restricted to loopback
/// callers because Vault has no authentication yet; behind a reverse proxy every caller looks
/// local, so add authentication before exposing these routes (see AdminEmbeddingsController).
/// </summary>
[ApiController]
[Route("api/admin")]
public sealed class AdminMaintenanceController : ControllerBase
{
    private readonly IEncryptionRotationService _rotationService;
    private readonly IStorageCheckService _storageCheckService;

    public AdminMaintenanceController(IEncryptionRotationService rotationService, IStorageCheckService storageCheckService)
    {
        _rotationService = rotationService;
        _storageCheckService = storageCheckService;
    }

    /// <summary>
    /// Re-encrypts every stored file with <c>Encryption:MasterKey</c> (new key in MasterKey, old key in
    /// PreviousMasterKey until this has run). Legacy plaintext files are encrypted too.
    /// </summary>
    [HttpPost("encryption/rotate")]
    [ProducesResponseType(typeof(EncryptionRotationResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<EncryptionRotationResultDto>> RotateEncryption(CancellationToken cancellationToken)
    {
        if (!IsLoopback())
        {
            return LocalOnlyProblem("Key rotation");
        }

        return Ok(await _rotationService.RotateAsync(cancellationToken));
    }

    /// <summary>Deletes stored files that no document references (see <c>GET /api/system/storage-check</c>).</summary>
    [HttpPost("storage/orphans/delete")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult> DeleteOrphanFiles(CancellationToken cancellationToken)
    {
        if (!IsLoopback())
        {
            return LocalOnlyProblem("Deleting orphaned files");
        }

        var deleted = await _storageCheckService.DeleteOrphansAsync(cancellationToken);
        return Ok(new { deleted });
    }

    private bool IsLoopback() => HttpContext.Connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote);

    private ObjectResult LocalOnlyProblem(string action) => Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "Forbidden",
        detail: $"{action} is only allowed from the local machine.");
}
