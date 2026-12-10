namespace PrivateRag.Application.Abstractions;

public interface IFileStorage
{
    Task<string> SaveAsync(
        string storedFileName,
        Stream content,
        CancellationToken cancellationToken = default);

    string GetFullPath(string storagePath);

    void Delete(string storagePath);
}
