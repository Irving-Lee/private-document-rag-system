namespace PrivateRag.Application.Abstractions;

/// <summary>
/// Stores original files. File names must be plain file names (no directory
/// separators); implementations are responsible for rejecting anything else.
/// With encryption enabled (ADR-0006) files are written in an AES-256-GCM envelope;
/// <see cref="OpenReadAsync"/> returns the original bytes either way.
/// </summary>
public interface IFileStorage
{
    Task<string> SaveAsync(
        string storedFileName,
        Stream content,
        CancellationToken cancellationToken = default);

    string GetFullPath(string storedFileName);

    void Delete(string storedFileName);

    /// <summary>The original file content (decrypted when the file is encrypted).</summary>
    Task<Stream> OpenReadAsync(string storedFileName, CancellationToken cancellationToken = default);

    /// <summary>Missing, plaintext (legacy) or encrypted with the current or another configured key.</summary>
    StorageFileKind GetFileKind(string storedFileName);

    /// <summary>Encrypts a legacy plaintext file in place when encryption is enabled.</summary>
    Task<EncryptionRewriteResult> EnsureEncryptedAsync(string storedFileName, CancellationToken cancellationToken = default);

    /// <summary>Re-encrypts a file with the current key (key rotation); no-op when it already uses it.</summary>
    Task<EncryptionRewriteResult> RewrapAsync(string storedFileName, CancellationToken cancellationToken = default);

    /// <summary>Plain file names in the storage directory (storage check, rotation).</summary>
    IReadOnlyList<string> EnumerateStoredFileNames();
}

public enum StorageFileKind
{
    Missing,
    Plaintext,
    EncryptedCurrentKey,
    EncryptedOtherKey,
}

public enum EncryptionRewriteResult
{
    Missing,
    Unchanged,
    Rewritten,
}
