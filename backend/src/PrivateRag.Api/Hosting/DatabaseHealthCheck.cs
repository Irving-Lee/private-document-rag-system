namespace PrivateRag.Api.Hosting;

using Microsoft.Extensions.Diagnostics.HealthChecks;
using PrivateRag.Application.SystemStatus;

/// <summary>Readiness check: reports unhealthy when PostgreSQL cannot be reached.</summary>
public sealed class DatabaseHealthCheck : IHealthCheck
{
    private readonly IDatabaseStatusService _databaseStatusService;

    public DatabaseHealthCheck(IDatabaseStatusService databaseStatusService)
    {
        _databaseStatusService = databaseStatusService;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var status = await _databaseStatusService.GetStatusAsync(cancellationToken);

        return status.IsConnected
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy(status.Message ?? "Database is not reachable.");
    }
}
