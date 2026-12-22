namespace PrivateRag.Application.SystemStatus;

/// <summary>
/// OCR configuration and a live tool check (ADR-0013). Never contains file paths.
/// <see cref="Available"/> is false when OCR is disabled.
/// </summary>
public sealed record OcrStatusDto(
    bool Enabled,
    bool Available,
    string? Version,
    string Languages,
    string? Message);

public interface IOcrStatusService
{
    Task<OcrStatusDto> GetStatusAsync(CancellationToken cancellationToken = default);
}
