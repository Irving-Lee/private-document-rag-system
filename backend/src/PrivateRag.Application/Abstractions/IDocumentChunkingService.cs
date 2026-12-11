using PrivateRag.Application.Chunks;

namespace PrivateRag.Application.Abstractions;

public interface IDocumentChunkingService
{
    Task<IReadOnlyList<DocumentChunkDto>?> GetChunksAsync(
        Guid documentId,
        CancellationToken cancellationToken = default);

    Task<RebuildDocumentChunksResultDto> RebuildChunksAsync(
        Guid documentId,
        CancellationToken cancellationToken = default);
}
