namespace PrivateRag.Application.Abstractions;

using PrivateRag.Application.Documents;

public interface IDocumentService
{
    Task<UploadResultDto> UploadAsync(
        Stream content,
        string originalFileName,
        long fileSizeBytes,
        UploadDocumentOptions options,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DocumentSummaryDto>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<DocumentSummaryDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<DocumentContentDto?> GetContentAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Queues a Ready or Failed document for re-ingestion.</summary>
    Task<DocumentSummaryDto> RequestReindexAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Removes the database rows and the stored file.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    DocumentConfigurationDto GetConfiguration();
}

public interface IDocumentChunkQueryService
{
    /// <summary>Returns null when the document does not exist.</summary>
    Task<PagedResultDto<DocumentChunkDto>?> GetChunksAsync(
        Guid documentId,
        int skip,
        int take,
        CancellationToken cancellationToken = default);
}
