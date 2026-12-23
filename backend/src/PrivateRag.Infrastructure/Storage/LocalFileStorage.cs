namespace PrivateRag.Infrastructure.Storage;

using Microsoft.Extensions.Options;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;
using PrivateRag.Infrastructure.Encryption;

/// <summary>
/// Stores original files on the local filesystem under
/// <see cref="DocumentStorageOptions.BasePath"/>. Only plain file names are
/// accepted, so a caller cannot escape the storage directory. When
/// <see cref="EncryptionOptions.Enabled"/> every new file is written in the AES-256-GCM
/// envelope of <see cref="FileEnvelope"/>; files written before encryption was enabled stay
/// readable and are encrypted on the next reindex.
/// </summary>
public sealed class LocalFileStorage : IFileStorage
{
    private readonly string _basePath;
    private readonly EncryptionOptions _encryption;
    private readonly byte[]? _currentKey;
    private readonly int _currentKeyId;
    private readonly Dictionary<int, byte[]> _keysById = [];

    public LocalFileStorage(IOptions<DocumentStorageOptions> options, IOptions<EncryptionOptions> encryption)
    {
        _basePath = Path.GetFullPath(options.Value.BasePath);
        Directory.CreateDirectory(_basePath);

        _encryption = encryption.Value;
        _encryption.Validate();

        if (!_encryption.Enabled)
        {
            return;
        }

        _currentKey = EncryptionOptions.DecodeKey(_encryption.MasterKey, "Encryption:MasterKey")!;
        _currentKeyId = FileEnvelope.KeyId(_currentKey);
        _keysById[_currentKeyId] = _currentKey;

        if (EncryptionOptions.DecodeKey(_encryption.PreviousMasterKey, "Encryption:PreviousMasterKey") is { } previous)
        {
            _keysById[FileEnvelope.KeyId(previous)] = previous;
        }
    }

    public async Task<string> SaveAsync(
        string storedFileName,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        var fullPath = GetFullPath(storedFileName);

        if (!_encryption.Enabled)
        {
            await using var target = OpenForCreate(fullPath);
            await content.CopyToAsync(target, cancellationToken);
            return storedFileName;
        }

        // AES-GCM authenticates the whole content, so it is encrypted in memory (files are size-limited on upload).
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        var data = FileEnvelope.Encrypt(_currentKey!, buffer.GetBuffer().AsSpan(0, (int)buffer.Length));

        await WriteAtomicAsync(fullPath, data, cancellationToken);
        return storedFileName;
    }

    public string GetFullPath(string storedFileName)
    {
        EnsureSafeFileName(storedFileName);
        return Path.Combine(_basePath, storedFileName);
    }

    public void Delete(string storedFileName)
    {
        var fullPath = GetFullPath(storedFileName);

        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
        }
    }

    public async Task<Stream> OpenReadAsync(string storedFileName, CancellationToken cancellationToken = default)
    {
        var data = await File.ReadAllBytesAsync(GetFullPath(storedFileName), cancellationToken);

        if (!FileEnvelope.IsEnvelope(data))
        {
            if (FileEnvelope.LooksTruncated(data))
            {
                throw new System.Security.Cryptography.CryptographicException(
                    $"Stored file '{storedFileName}' is a truncated encrypted file.");
            }

            return new MemoryStream(data, writable: false);
        }

        var plaintext = FileEnvelope.Decrypt(data, ResolveKey);
        return new MemoryStream(plaintext, writable: false);
    }

    public StorageFileKind GetFileKind(string storedFileName)
    {
        var fullPath = GetFullPath(storedFileName);

        if (!File.Exists(fullPath))
        {
            return StorageFileKind.Missing;
        }

        using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        Span<byte> header = stackalloc byte[FileEnvelope.HeaderLength];

        if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < FileEnvelope.HeaderLength ||
            !FileEnvelope.IsEnvelope(header))
        {
            return StorageFileKind.Plaintext;
        }

        var keyId = BitConverter.ToInt32(header[5..]);
        return keyId == _currentKeyId ? StorageFileKind.EncryptedCurrentKey : StorageFileKind.EncryptedOtherKey;
    }

    public Task<EncryptionRewriteResult> EnsureEncryptedAsync(string storedFileName, CancellationToken cancellationToken = default) =>
        GetFileKind(storedFileName) switch
        {
            StorageFileKind.Missing => Task.FromResult(EncryptionRewriteResult.Missing),
            StorageFileKind.Plaintext => RewriteAsync(storedFileName, cancellationToken),
            _ => Task.FromResult(EncryptionRewriteResult.Unchanged),
        };

    public Task<EncryptionRewriteResult> RewrapAsync(string storedFileName, CancellationToken cancellationToken = default) =>
        // Only files of another configured key are rewritten; current-key files and legacy plaintext stay
        // as they are (EnsureEncryptedAsync encrypts plaintext during ingestion).
        GetFileKind(storedFileName) == StorageFileKind.EncryptedOtherKey
            ? RewriteAsync(storedFileName, cancellationToken)
            : Task.FromResult(EncryptionRewriteResult.Unchanged);

    public IReadOnlyList<string> EnumerateStoredFileNames() =>
        Directory.EnumerateFiles(_basePath)
            .Select(Path.GetFileName)
            .Where(name => name is not null)
            .Select(name => name!)
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>Decrypts with any configured key and writes the result with the current key.</summary>
    private async Task<EncryptionRewriteResult> RewriteAsync(string storedFileName, CancellationToken cancellationToken)
    {
        var fullPath = GetFullPath(storedFileName);

        using var content = await OpenReadAsync(storedFileName, cancellationToken);
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);

        byte[] data = _encryption.Enabled
            ? FileEnvelope.Encrypt(_currentKey!, buffer.GetBuffer().AsSpan(0, (int)buffer.Length))
            : buffer.ToArray();

        await WriteAtomicAsync(fullPath, data, cancellationToken);
        return EncryptionRewriteResult.Rewritten;
    }

    private byte[]? ResolveKey(int keyId) => _keysById.TryGetValue(keyId, out var key) ? key : null;

    private static FileStream OpenForCreate(string fullPath) => new(
        fullPath,
        FileMode.CreateNew,
        FileAccess.Write,
        FileShare.None,
        bufferSize: 81920,
        FileOptions.Asynchronous | FileOptions.SequentialScan);

    /// <summary>Writes to a temporary file in the same directory, then replaces the target in one step.</summary>
    private static async Task WriteAtomicAsync(string fullPath, byte[] data, CancellationToken cancellationToken)
    {
        var tempPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            await using (var temp = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 81920, FileOptions.Asynchronous))
            {
                await temp.WriteAsync(data, cancellationToken);
                await temp.FlushAsync(cancellationToken);
            }

            File.Move(tempPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    private static void EnsureSafeFileName(string storedFileName)
    {
        if (string.IsNullOrWhiteSpace(storedFileName) ||
            !string.Equals(Path.GetFileName(storedFileName), storedFileName, StringComparison.Ordinal) ||
            storedFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            storedFileName is "." or "..")
        {
            throw new ArgumentException("Stored file names must be plain file names.", nameof(storedFileName));
        }
    }
}
