namespace PrivateRag.Infrastructure.Tests;

using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;
using PrivateRag.Infrastructure.Encryption;
using PrivateRag.Infrastructure.Storage;
using PrivateRag.Infrastructure.SystemStatus;

/// <summary>Stored-file encryption (ADR-0006): envelope format, legacy plaintext, key rotation and failure modes.</summary>
public sealed class FileEncryptionTests : IDisposable
{
    private static readonly byte[] KeyA = RandomNumberGenerator.GetBytes(32);
    private static readonly byte[] KeyB = RandomNumberGenerator.GetBytes(32);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "privaterag-enc-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static string B64(byte[] key) => Convert.ToBase64String(key);

    private LocalFileStorage Storage(byte[]? key = null, byte[]? previous = null, bool enabled = true) =>
        new(
            Options.Create(new DocumentStorageOptions { BasePath = _directory }),
            Options.Create(new EncryptionOptions { Enabled = enabled, MasterKey = key is null ? null : B64(key), PreviousMasterKey = previous is null ? null : B64(previous) }));

    private async Task SaveAsync(LocalFileStorage storage, string name, string text) =>
        await storage.SaveAsync(name, new MemoryStream(Encoding.UTF8.GetBytes(text)));

    private async Task<string> ReadAsync(IFileStorage storage, string name)
    {
        await using var stream = await storage.OpenReadAsync(name);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync();
    }

    [Fact]
    public async Task SavedFile_IsEncryptedOnDisk_AndReadsBackUnchanged()
    {
        var storage = Storage(KeyA);
        await SaveAsync(storage, "a.txt", "monthly rent 2,400");

        var onDisk = await File.ReadAllBytesAsync(storage.GetFullPath("a.txt"));

        Assert.True(FileEnvelope.IsEnvelope(onDisk));
        Assert.DoesNotContain("monthly rent", Encoding.UTF8.GetString(onDisk));
        Assert.Equal("monthly rent 2,400", await ReadAsync(storage, "a.txt"));
        Assert.Equal(StorageFileKind.EncryptedCurrentKey, storage.GetFileKind("a.txt"));
    }

    [Fact]
    public async Task TamperedFile_IsRejected()
    {
        var storage = Storage(KeyA);
        await SaveAsync(storage, "a.txt", "monthly rent 2,400");

        var path = storage.GetFullPath("a.txt");
        var bytes = await File.ReadAllBytesAsync(path);
        bytes[^20] ^= 0x01;
        await File.WriteAllBytesAsync(path, bytes);

        await Assert.ThrowsAsync<CryptographicException>(() => storage.OpenReadAsync("a.txt"));
    }

    [Fact]
    public async Task TamperedHeader_IsRejected()
    {
        var storage = Storage(KeyA);
        await SaveAsync(storage, "a.txt", "monthly rent 2,400");

        var path = storage.GetFullPath("a.txt");
        var bytes = await File.ReadAllBytesAsync(path);
        bytes[6] ^= 0x10; // key id is authenticated
        await File.WriteAllBytesAsync(path, bytes);

        await Assert.ThrowsAsync<CryptographicException>(() => storage.OpenReadAsync("a.txt"));
    }

    [Fact]
    public async Task FileOfAnUnconfiguredKey_IsRejectedWithInstructions()
    {
        await SaveAsync(Storage(KeyA), "a.txt", "text");

        var exception = await Assert.ThrowsAsync<CryptographicException>(() => Storage(KeyB).OpenReadAsync("a.txt"));
        Assert.Contains("PreviousMasterKey", exception.Message);
    }

    [Fact]
    public async Task PreviousKey_StillDecrypts_AndKindIsOtherKey()
    {
        await SaveAsync(Storage(KeyA), "a.txt", "old file");

        var rotatedConfig = Storage(KeyB, previous: KeyA);
        Assert.Equal("old file", await ReadAsync(rotatedConfig, "a.txt"));
        Assert.Equal(StorageFileKind.EncryptedOtherKey, rotatedConfig.GetFileKind("a.txt"));
    }

    [Fact]
    public async Task Rotation_ReencryptsPreviousKeyFilesWithTheCurrentKey()
    {
        await SaveAsync(Storage(KeyA), "old.txt", "old file");
        await SaveAsync(Storage(KeyB), "current.txt", "new file");

        var storage = Storage(KeyB, previous: KeyA);
        var result = await new EncryptionRotationService(storage, Options.Create(new EncryptionOptions { MasterKey = B64(KeyB), PreviousMasterKey = B64(KeyA) }), NullLogger<EncryptionRotationService>.Instance)
            .RotateAsync();

        Assert.Equal((1, 1, 0), (result.Rotated, result.AlreadyCurrent, result.Failed));
        Assert.Equal(StorageFileKind.EncryptedCurrentKey, storage.GetFileKind("old.txt"));
        Assert.Equal("old file", await ReadAsync(Storage(KeyB), "old.txt")); // no previous key needed any more
    }

    [Fact]
    public async Task LegacyPlaintext_IsReadable_AndEncryptedInPlace()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(Path.Combine(_directory, "legacy.txt"), "plain old file");

        var storage = Storage(KeyA);
        Assert.Equal(StorageFileKind.Plaintext, storage.GetFileKind("legacy.txt"));
        Assert.Equal("plain old file", await ReadAsync(storage, "legacy.txt"));

        Assert.Equal(EncryptionRewriteResult.Rewritten, await storage.EnsureEncryptedAsync("legacy.txt"));
        Assert.Equal(StorageFileKind.EncryptedCurrentKey, storage.GetFileKind("legacy.txt"));
        Assert.True(FileEnvelope.IsEnvelope(await File.ReadAllBytesAsync(storage.GetFullPath("legacy.txt"))));
        Assert.Equal("plain old file", await ReadAsync(storage, "legacy.txt"));
        Assert.Equal(EncryptionRewriteResult.Unchanged, await storage.EnsureEncryptedAsync("legacy.txt"));
    }

    [Fact]
    public async Task Disabled_StoresPlaintext_AndNeedsNoKey()
    {
        var storage = Storage(enabled: false);
        await SaveAsync(storage, "a.txt", "plain");

        Assert.Equal("plain", await File.ReadAllTextAsync(storage.GetFullPath("a.txt")));
        Assert.Equal(StorageFileKind.Plaintext, storage.GetFileKind("a.txt"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not base64!")]
    [InlineData("c2hvcnQ=")]
    public void MissingOrMalformedKey_FailsValidation(string? key)
    {
        var options = new EncryptionOptions { MasterKey = key };

        var exception = Assert.Throws<InvalidOperationException>(options.Validate);
        Assert.Contains("Encryption:MasterKey", exception.Message);
    }

    [Fact]
    public void MissingKey_DoesNotStopTheStorageFromBeingCreatedButValidateDoes() =>
        Assert.Throws<InvalidOperationException>(() => Storage());
}
