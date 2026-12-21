namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Embeddings;
using PrivateRag.Domain.Entities;
using PrivateRag.Domain.Enums;

/// <summary>Embedding stage of the document lifecycle (Phase 4, step 5) and the embedded-text helper.</summary>
public sealed class EmbeddingPipelineDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    // ---- EmbeddedText ----

    [Fact]
    public void Compose_JoinsHeaderAndTextWithBlankLine()
    {
        Assert.Equal("lease (Lease) › Clause 3\n\nThe tenant shall", EmbeddedText.Compose("lease (Lease) › Clause 3", "The tenant shall"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Compose_WithoutHeader_IsPlainText(string? header)
    {
        Assert.Equal("Body", EmbeddedText.Compose(header, "Body"));
    }

    [Fact]
    public void Hash_IsStableLowercaseSha256AndDependsOnHeaderAndText()
    {
        var hash = EmbeddedText.Hash("Header", "Body");

        Assert.Equal(64, hash.Length);
        Assert.Equal(hash.ToLowerInvariant(), hash);
        Assert.Equal(hash, EmbeddedText.Hash("Header", "Body"));
        Assert.NotEqual(hash, EmbeddedText.Hash("Header 2", "Body"));
        Assert.NotEqual(hash, EmbeddedText.Hash("Header", "Body 2"));
    }

    [Fact]
    public void Hash_HandlesNonAsciiText()
    {
        var hash = EmbeddedText.Hash("Mieter (Lease) › Klause 3", "Die Miete beträgt 1.200 € 😀");

        Assert.Equal(64, hash.Length);
        Assert.NotEqual(EmbeddedText.Hash("Mieter (Lease) › Klause 3", "Die Miete beträgt 1.200 €"), hash);
    }

    // ---- Document ----

    [Fact]
    public void ReadyWithoutEmbedding_KeepsChunkCountAndNoModel()
    {
        var document = Chunked();

        document.MarkReady(pageCount: 2, chunkCount: 7, embeddingModelId: null, Now);

        Assert.Equal(DocumentStatus.Ready, document.Status);
        Assert.Null(document.EmbeddingModelId);
        Assert.Equal(7, document.ChunkCount);
        Assert.Equal(0, document.EmbeddedChunkCount);
    }

    [Fact]
    public void ReadyFromChunking_CannotRecordModel()
    {
        var document = Chunked();

        Assert.Throws<InvalidOperationException>(() => document.MarkReady(1, 45, "bge-m3", Now));
    }

    [Fact]
    public void Embedding_ReportsProgressAndRequiresEveryChunkBeforeReady()
    {
        var document = Chunked();
        document.StartEmbedding(Now);
        document.ReportEmbeddingProgress(chunkCount: 45, embeddedChunkCount: 12, Now);

        Assert.Equal(DocumentStatus.Embedding, document.Status);
        Assert.Equal(45, document.ChunkCount);
        Assert.Equal(12, document.EmbeddedChunkCount);

        Assert.Throws<InvalidOperationException>(() => document.MarkReady(1, 45, "bge-m3", Now));

        document.ReportEmbeddingProgress(45, 45, Now);
        document.MarkReady(1, 45, "bge-m3", Now);

        Assert.Equal(DocumentStatus.Ready, document.Status);
        Assert.Equal("bge-m3", document.EmbeddingModelId);
    }

    [Fact]
    public void Embedding_RejectsImpossibleProgress()
    {
        var document = Chunked();
        document.StartEmbedding(Now);

        Assert.Throws<ArgumentOutOfRangeException>(() => document.ReportEmbeddingProgress(5, 6, Now));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.ReportEmbeddingProgress(-1, 0, Now));
    }

    [Fact]
    public void ProgressOutsideEmbeddingStatus_IsRejected()
    {
        var document = Chunked();

        Assert.Throws<InvalidOperationException>(() => document.ReportEmbeddingProgress(1, 0, Now));
    }

    [Fact]
    public void EmbeddingFailure_IsRetryableViaReindexAndClearsCounts()
    {
        var document = Chunked();
        document.StartEmbedding(Now);
        document.ReportEmbeddingProgress(3, 0, Now);
        document.MarkFailed("provider down", Now);

        Assert.Equal(DocumentStatus.Failed, document.Status);
        Assert.True(document.CanReindex);

        document.RequestReindex(Now);

        Assert.Equal(DocumentStatus.Uploaded, document.Status);
        Assert.Equal(0, document.ChunkCount);
        Assert.Equal(0, document.EmbeddedChunkCount);
        Assert.Null(document.EmbeddingModelId);
        Assert.Null(document.ErrorMessage);
    }

    [Fact]
    public void Chunk_RecordsEmbeddedTextHash()
    {
        var chunk = new DocumentChunk(Guid.NewGuid(), 0, "text", 0, 4, 1, 1, Now);

        chunk.RecordEmbeddedTextHash(EmbeddedText.Hash("Header", "text"));
        Assert.Equal(EmbeddedText.Hash("Header", "text"), chunk.EmbeddedTextHash);

        Assert.Throws<ArgumentException>(() => chunk.RecordEmbeddedTextHash("short"));
        Assert.Throws<ArgumentException>(() => chunk.RecordEmbeddedTextHash(" "));
    }

    private static Document Chunked()
    {
        var document = Document.Create(
            Guid.NewGuid(),
            "lease.txt",
            "x.txt",
            new string('a', 64),
            "text/plain",
            ".txt",
            10,
            DocumentType.Lease,
            [],
            null,
            Now);
        document.StartExtraction(Now);
        document.StartChunking(Now);
        return document;
    }
}
