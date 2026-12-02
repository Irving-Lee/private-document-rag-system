namespace PrivateRag.Application.SystemStatus;

public sealed record DatabaseStatusResult(
    bool IsConnected,
    string Provider,
    string Database,
    string? Message);
