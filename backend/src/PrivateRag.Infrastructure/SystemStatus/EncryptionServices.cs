namespace PrivateRag.Infrastructure.SystemStatus;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.SystemStatus;
using PrivateRag.Domain.Enums;
using PrivateRag.Infrastructure.Persistence;

public sealed class EncryptionStatusService : IEncryptionStatusService
{
    private readonly AppDbContext _db;
    private readonly IFileStorage _fileStorage;
    private readonly EncryptionOptions _options;

    public EncryptionStatusService(AppDbContext db, IFileStorage fileStorage, IOptions<EncryptionOptions> options)
    {
        _db = db;
        _fileStorage = fileStorage;
        _options = options.Value;
    }

    public async Task<EncryptionStatusDto> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var storedNames = await _db.Documents
            .AsNoTracking()
            .Select(d => d.StoredFileName)
            .ToListAsync(cancellationToken);

        int current = 0, other = 0, plaintext = 0, missing = 0;

        foreach (var name in storedNames)
        {
            switch (_fileStorage.GetFileKind(name))
            {
                case StorageFileKind.EncryptedCurrentKey: current++; break;
                case StorageFileKind.EncryptedOtherKey: other++; break;
                case StorageFileKind.Missing: missing++; break;
                default: plaintext++; break;
            }
        }

        var message = (_options.Enabled, plaintext, other) switch
        {
            (false, _, _) => "Encryption is disabled (Encryption:Enabled=false); files are stored as plaintext.",
            (true, > 0, _) => $"{plaintext} file(s) are plaintext. They are encrypted on the next reindex, or now with POST /api/admin/encryption/rotate.",
            (true, _, > 0) => $"{other} file(s) still use the previous key. Run POST /api/admin/encryption/rotate, then remove Encryption:PreviousMasterKey.",
            _ => null,
        };

        return new EncryptionStatusDto(_options.Enabled, current, other, plaintext, missing, message);
    }
}

public sealed class EncryptionRotationService : IEncryptionRotationService
{
    private readonly IFileStorage _fileStorage;
    private readonly EncryptionOptions _options;
    private readonly ILogger<EncryptionRotationService> _logger;

    public EncryptionRotationService(IFileStorage fileStorage, IOptions<EncryptionOptions> options, ILogger<EncryptionRotationService> logger)
    {
        _fileStorage = fileStorage;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<EncryptionRotationResultDto> RotateAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return new EncryptionRotationResultDto(false, 0, 0, 0);
        }

        int rotated = 0, unchanged = 0, failed = 0;

        foreach (var name in _fileStorage.EnumerateStoredFileNames())
        {
            try
            {
                // Plaintext (legacy) files are encrypted too; files of another key are re-encrypted with the current one.
                var result = await _fileStorage.EnsureEncryptedAsync(name, cancellationToken);
                if (result == EncryptionRewriteResult.Unchanged)
                {
                    result = await _fileStorage.RewrapAsync(name, cancellationToken);
                }

                if (result == EncryptionRewriteResult.Rewritten)
                {
                    rotated++;
                }
                else
                {
                    unchanged++;
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failed++;
                _logger.LogWarning(exception, "Could not re-encrypt stored file {StoredFileName}", name);
            }
        }

        _logger.LogInformation("Encryption rotation: {Rotated} re-encrypted, {Unchanged} unchanged, {Failed} failed", rotated, unchanged, failed);
        return new EncryptionRotationResultDto(true, rotated, unchanged, failed);
    }
}

public sealed class StorageCheckService : IStorageCheckService
{
    private readonly AppDbContext _db;
    private readonly IFileStorage _fileStorage;
    private readonly ILogger<StorageCheckService> _logger;

    public StorageCheckService(AppDbContext db, IFileStorage fileStorage, ILogger<StorageCheckService> logger)
    {
        _db = db;
        _fileStorage = fileStorage;
        _logger = logger;
    }

    public async Task<StorageCheckDto> CheckAsync(CancellationToken cancellationToken = default)
    {
        var (missing, orphans) = await CompareAsync(cancellationToken);

        return new StorageCheckDto(
            missing.Select(d => new MissingFileDto(d.Id, d.OriginalFileName, d.Status.ToString())).ToList(),
            orphans);
    }

    public async Task<int> DeleteOrphansAsync(CancellationToken cancellationToken = default)
    {
        var (_, orphans) = await CompareAsync(cancellationToken);

        foreach (var name in orphans)
        {
            _fileStorage.Delete(name);
        }

        if (orphans.Count > 0)
        {
            _logger.LogWarning("Deleted {Count} orphaned stored file(s)", orphans.Count);
        }

        return orphans.Count;
    }

    private async Task<(List<(Guid Id, string OriginalFileName, DocumentStatus Status)> Missing, List<string> Orphans)> CompareAsync(
        CancellationToken cancellationToken)
    {
        var documents = await _db.Documents
            .AsNoTracking()
            .Select(d => new { d.Id, d.OriginalFileName, d.StoredFileName, d.Status })
            .ToListAsync(cancellationToken);

        var referenced = documents.Select(d => d.StoredFileName).ToHashSet(StringComparer.Ordinal);
        var missing = documents
            .Where(d => !File.Exists(_fileStorage.GetFullPath(d.StoredFileName)))
            .Select(d => (d.Id, d.OriginalFileName, d.Status))
            .ToList();

        var orphans = _fileStorage.EnumerateStoredFileNames()
            .Where(name => !referenced.Contains(name))
            .ToList();

        return (missing, orphans);
    }
}
