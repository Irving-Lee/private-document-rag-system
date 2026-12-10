namespace PrivateRag.Application.Abstractions;

public interface ITextExtractor
{
    Task<string> ExtractAsync(
        string absoluteFilePath,
        string extension,
        CancellationToken cancellationToken = default);
}
