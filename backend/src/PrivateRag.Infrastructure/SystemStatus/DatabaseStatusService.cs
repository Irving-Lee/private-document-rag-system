namespace PrivateRag.Infrastructure.SystemStatus;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PrivateRag.Application.SystemStatus;
using PrivateRag.Infrastructure.Persistence;

public sealed class DatabaseStatusService : IDatabaseStatusService
{
    private const string ProviderName = "PostgreSQL";

    private readonly AppDbContext _dbContext;
    private readonly ILogger<DatabaseStatusService> _logger;

    public DatabaseStatusService(AppDbContext dbContext, ILogger<DatabaseStatusService> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task<DatabaseStatusResult> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var databaseName = _dbContext.Database.GetDbConnection().Database;
            var isConnected = await _dbContext.Database.CanConnectAsync(cancellationToken);

            return isConnected
                ? new DatabaseStatusResult(true, ProviderName, databaseName, null)
                : new DatabaseStatusResult(false, ProviderName, databaseName,
                    "PostgreSQL did not respond to the connectivity check.");
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "PostgreSQL connectivity check failed.");

            return new DatabaseStatusResult(false, ProviderName, "unknown",
                "Unable to connect to PostgreSQL. Verify the Docker container is running.");
        }
    }
}
