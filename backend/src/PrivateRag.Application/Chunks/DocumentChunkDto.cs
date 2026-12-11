namespace PrivateRag.Application.Chunks;

public sealed record DocumentChunkDto(
    Guid Id,
    Guid DocumentId,
    int ChunkIndex,
    string TextContent,
    int CharacterCount,
    int StartCharacterIndex,
    int EndCharacterIndex,
    DateTimeOffset CreatedAt);
