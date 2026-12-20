namespace PrivateRag.Infrastructure.Storage;

using Microsoft.Extensions.Options;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Configuration;

/// <summary>
/// Stores original files on the local filesystem under
/// <see cref="DocumentStorageOptions.BasePath"/>. Only plain file names are
/// accepted, so a caller cannot escape the storage directory.
/// </summary>
public sealed class LocalFileStorage : IFileStorage
{
    private readonly string _basePath;

    public LocalFileStorage(IOptions<DocumentStorageOptions> options)
    {
        _basePath = Path.GetFullPath(options.Value.BasePath);
        Directory.CreateDirectory(_basePath);
    }

    public async Task<string> SaveAsync(
        string storedFileName,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        var fullPath = GetFullPath(storedFileName);

        await using var target = new FileStream(
            fullPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        await content.CopyToAsync(target, cancellationToken);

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
