namespace PrivateRag.Application.SystemStatus;

/// <summary>Encryption of stored files (ADR-0006). Counts only; never the key.</summary>
public sealed record EncryptionStatusDto(
    bool Enabled,
    int FilesEncryptedCurrentKey,
    int FilesEncryptedPreviousKey,
    int FilesPlaintext,
    int FilesMissing,
    string? Message);

public interface IEncryptionStatusService
{
    Task<EncryptionStatusDto> GetStatusAsync(CancellationToken cancellationToken = default);
}

/// <summary>Result of re-encrypting every stored file with the current master key.</summary>
public sealed record EncryptionRotationResultDto(bool EncryptionEnabled, int Rotated, int AlreadyCurrent, int Failed);

public interface IEncryptionRotationService
{
    Task<EncryptionRotationResultDto> RotateAsync(CancellationToken cancellationToken = default);
}

public sealed record MissingFileDto(Guid DocumentId, string OriginalFileName, string Status);

/// <summary>FR-7 housekeeping: database rows without a stored file and stored files without a row.</summary>
public sealed record StorageCheckDto(IReadOnlyList<MissingFileDto> MissingFiles, IReadOnlyList<string> OrphanFiles);

public interface IStorageCheckService
{
    Task<StorageCheckDto> CheckAsync(CancellationToken cancellationToken = default);

    /// <summary>Deletes stored files that no document references; returns how many were removed.</summary>
    Task<int> DeleteOrphansAsync(CancellationToken cancellationToken = default);
}
