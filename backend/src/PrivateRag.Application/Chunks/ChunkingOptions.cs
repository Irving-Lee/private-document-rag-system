namespace PrivateRag.Application.Chunks;

/// <summary>
/// Bound from the "Chunking" configuration section. Sizes are in UTF-16 code units.
/// The chunker packs whole structural blocks (headings, paragraphs, list runs, tables)
/// until <see cref="TargetSize"/>, never lets a chunk with content grow past
/// <see cref="MaxSize"/>, and merges a trailing chunk smaller than <see cref="MinSize"/>.
/// </summary>
public sealed class ChunkingOptions
{
    public const string SectionName = "Chunking";

    public const int DefaultTargetSize = 2000;
    public const int DefaultMaxSize = 2400;
    public const int DefaultMinSize = 1000;
    public const int DefaultOverlapSize = 200;

    /// <summary>Vault §6.2 "very large files": chunks beyond this count are not indexed.</summary>
    public const int DefaultMaxChunksPerDocument = 2000;

    /// <summary>Maximum length of a stored section path (database column is 512).</summary>
    public const int MaxSectionPathLength = 480;

    /// <summary>Rough characters per token used for <c>TokenCount</c> until a model tokenizer is wired in.</summary>
    public const int EstimatedCharsPerToken = 4;

    public int TargetSize { get; set; } = DefaultTargetSize;

    public int MaxSize { get; set; } = DefaultMaxSize;

    public int MinSize { get; set; } = DefaultMinSize;

    public int OverlapSize { get; set; } = DefaultOverlapSize;

    /// <summary>Cap per document (ADR-0018): the text is chunked in order and dropped after this many chunks.</summary>
    public int MaxChunksPerDocument { get; set; } = DefaultMaxChunksPerDocument;

    public void Validate()
    {
        if (TargetSize <= 0)
        {
            throw new InvalidOperationException("Chunk target size must be greater than 0.");
        }

        if (MaxSize < TargetSize)
        {
            throw new InvalidOperationException("Chunk max size must be greater than or equal to the target size.");
        }

        if (MinSize <= 0 || MinSize > TargetSize)
        {
            throw new InvalidOperationException("Chunk min size must be greater than 0 and not greater than the target size.");
        }

        if (OverlapSize < 0 || OverlapSize >= TargetSize)
        {
            throw new InvalidOperationException("Chunk overlap size must be between 0 (inclusive) and the target size (exclusive).");
        }

        if (MaxChunksPerDocument <= 0)
        {
            throw new InvalidOperationException("Chunk max chunks per document must be greater than 0.");
        }
    }

    public static int EstimateTokens(int characterCount) => (characterCount + EstimatedCharsPerToken - 1) / EstimatedCharsPerToken;
}
