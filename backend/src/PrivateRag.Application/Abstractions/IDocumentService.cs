using PrivateRag.Application.Documents;

namespace PrivateRag.Application.Abstractions;

public interface IDocumentService
{
    Task<UploadResultDto> UploadAsync(
        Stream content,
        string originalFileName,
        long fileSizeBytes,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DocumentSummaryDto>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<DocumentSummaryDto?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<DocumentContentDto?> GetContentAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default);
}
