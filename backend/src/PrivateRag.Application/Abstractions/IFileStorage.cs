namespace PrivateRag.Application.Abstractions;

/// <summary>
/// Stores original files. File names must be plain file names (no directory
/// separators); implementations are responsible for rejecting anything else.
/// </summary>
public interface IFileStorage
{
    Task<string> SaveAsync(
        string storedFileName,
        Stream content,
        CancellationToken cancellationToken = default);

    string GetFullPath(string storedFileName);

    void Delete(string storedFileName);
}
