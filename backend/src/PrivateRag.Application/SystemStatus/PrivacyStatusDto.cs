namespace PrivateRag.Application.SystemStatus;

/// <summary>
/// Privacy posture (ADR-0015, M4). Shows which services can receive data and whether any document
/// is currently without vectors because its cloud embedding was skipped. Never contains endpoints' secrets.
/// </summary>
public sealed record PrivacyStatusDto(
    string Mode,
    bool LocalOnly,
    string EmbeddingProvider,
    string EmbeddingModel,
    bool EmbeddingEnabled,
    bool EmbeddingEndpointLocal,
    string ChatModel,
    bool ChatEndpointLocal,
    bool CloudEmbeddingUsed,
    int DocumentsWithoutVectors,
    string? Message);

public interface IPrivacyStatusService
{
    Task<PrivacyStatusDto> GetStatusAsync(CancellationToken cancellationToken = default);
}
