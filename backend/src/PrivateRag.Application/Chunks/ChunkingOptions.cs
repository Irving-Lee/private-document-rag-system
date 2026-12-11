namespace PrivateRag.Application.Chunks;

public sealed class ChunkingOptions
{
    public const int DefaultChunkSize = 1000;
    public const int DefaultChunkOverlap = 200;

    public int ChunkSize { get; init; } = DefaultChunkSize;

    public int ChunkOverlap { get; init; } = DefaultChunkOverlap;

    public void Validate()
    {
        if (ChunkSize <= 0)
        {
            throw new InvalidOperationException("Chunk size must be greater than 0.");
        }

        if (ChunkOverlap < 0)
        {
            throw new InvalidOperationException("Chunk overlap must be greater than or equal to 0.");
        }

        if (ChunkOverlap >= ChunkSize)
        {
            throw new InvalidOperationException("Chunk overlap must be less than chunk size.");
        }
    }
}
