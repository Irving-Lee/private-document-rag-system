namespace PrivateRag.Application.SystemStatus;

public interface IDatabaseStatusService
{
    Task<DatabaseStatusResult> GetStatusAsync(CancellationToken cancellationToken = default);
}
