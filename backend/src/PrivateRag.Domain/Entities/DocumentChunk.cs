namespace PrivateRag.Domain.Entities;

public sealed class DocumentChunk
{
    private DocumentChunk()
    {
    }

    public DocumentChunk(
        Guid documentId,
        int chunkIndex,
        string textContent,
        int startCharacterIndex,
        int endCharacterIndex,
        DateTimeOffset createdAt)
    {
        if (documentId == Guid.Empty)
        {
            throw new ArgumentException("Document id cannot be empty.", nameof(documentId));
        }

        if (chunkIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(chunkIndex), "Chunk index cannot be negative.");
        }

        if (string.IsNullOrWhiteSpace(textContent))
        {
            throw new ArgumentException("Chunk text content cannot be empty.", nameof(textContent));
        }

        if (startCharacterIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(startCharacterIndex), "Start character index cannot be negative.");
        }

        if (endCharacterIndex < startCharacterIndex)
        {
            throw new ArgumentOutOfRangeException(nameof(endCharacterIndex), "End character index cannot be before the start character index.");
        }

        Id = Guid.NewGuid();
        DocumentId = documentId;
        ChunkIndex = chunkIndex;
        TextContent = textContent;
        CharacterCount = textContent.Length;
        StartCharacterIndex = startCharacterIndex;
        EndCharacterIndex = endCharacterIndex;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public Guid DocumentId { get; private set; }

    public Document Document { get; private set; } = null!;

    public int ChunkIndex { get; private set; }

    public string TextContent { get; private set; } = string.Empty;

    public int CharacterCount { get; private set; }

    public int StartCharacterIndex { get; private set; }

    public int EndCharacterIndex { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
