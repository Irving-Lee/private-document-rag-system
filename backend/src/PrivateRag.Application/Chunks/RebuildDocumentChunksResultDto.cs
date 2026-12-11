namespace PrivateRag.Application.Chunks;

public sealed record RebuildDocumentChunksResultDto(
    Guid DocumentId,
    int ChunkCount,
    int ChunkSize,
    int ChunkOverlap);
