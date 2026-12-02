using Microsoft.AspNetCore.Mvc;

namespace PrivateRag.Api.Controllers;

[ApiController]
[Route("health")]
public sealed class HealthController : ControllerBase
{
    [HttpGet]
    public ActionResult<HealthResponse> Get()
    {
        return Ok(new HealthResponse(
            Status: "Healthy",
            Service: "PrivateRag.Api",
            TimestampUtc: DateTimeOffset.UtcNow));
    }
}

public sealed record HealthResponse(string Status, string Service, DateTimeOffset TimestampUtc);
