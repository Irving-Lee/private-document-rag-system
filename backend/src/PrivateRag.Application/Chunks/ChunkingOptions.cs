namespace PrivateRag.Application.Chunks;

/// <summary>
/// Bound from the "Chunking" configuration section.
/// Sizes are in UTF-16 code units; overlap is a percentage of the chunk size.
/// </summary>
public sealed class ChunkingOptions
{
    public const string SectionName = "Chunking";

    public const int DefaultChunkSize = 1000;
    public const int DefaultChunkOverlap = 200;

    public int ChunkSize { get; set; } = DefaultChunkSize;

    public int ChunkOverlap { get; set; } = DefaultChunkOverlap;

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
