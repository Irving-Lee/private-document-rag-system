namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Chunks;
using PrivateRag.Domain.Entities;
using PrivateRag.Domain.Enums;

/// <summary>
/// Vault §5.2 / ADR-0018: a new upload with the same file name supersedes the previous version,
/// and a per-document chunk cap reports truncation instead of failing silently.
/// </summary>
public sealed class DocumentVersioningTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    private static Document CreateReady(int version = 1)
    {
        var document = Document.Create(
            Guid.NewGuid(), "lease.pdf", "stored.pdf", Guid.NewGuid().ToString("N"), "application/pdf", ".pdf",
            1000, DocumentType.Lease, ["2026"], null, Now, version: version);
        document.StartExtraction(Now);
        document.StartChunking(Now);
        document.MarkReady(pageCount: 3, chunkCount: 4, embeddingModelId: null, Now);
        return document;
    }

    [Fact]
    public void Superseding_a_ready_document_records_the_replacement()
    {
        var old = CreateReady();
        var newer = Guid.NewGuid();

        old.MarkSuperseded(newer, Now);

        Assert.Equal(DocumentStatus.Superseded, old.Status);
        Assert.Equal(newer, old.SupersededById);
        Assert.True(old.IsSuperseded);
        Assert.False(old.IsTransient);
        Assert.False(old.CanReindex);
    }

    [Fact]
    public void Superseding_works_while_the_document_is_still_ingesting()
    {
        var document = Document.Create(
            Guid.NewGuid(), "lease.pdf", "stored.pdf", "abc", "application/pdf", ".pdf",
            10, DocumentType.Lease, null, null, Now);
        document.StartExtraction(Now);

        document.MarkSuperseded(Guid.NewGuid(), Now);

        Assert.Equal(DocumentStatus.Superseded, document.Status);
    }

    [Fact]
    public void A_document_cannot_supersede_itself_or_use_an_empty_id()
    {
        var document = CreateReady();

        Assert.Throws<ArgumentException>(() => document.MarkSuperseded(document.Id, Now));
        Assert.Throws<ArgumentException>(() => document.MarkSuperseded(Guid.Empty, Now));
        Assert.Equal(DocumentStatus.Ready, document.Status);
    }

    [Fact]
    public void A_late_ingestion_run_cannot_change_a_superseded_document()
    {
        var document = CreateReady();
        document.RequestReindex(Now);
        document.StartExtraction(Now);
        document.StartChunking(Now);
        document.MarkSuperseded(Guid.NewGuid(), Now);

        Assert.Throws<InvalidOperationException>(() => document.MarkReady(1, 1, null, Now));
        document.MarkFailed("anything", Now);
        Assert.Throws<InvalidOperationException>(() => document.RequestReindex(Now));

        Assert.Equal(DocumentStatus.Superseded, document.Status);
        Assert.Null(document.ErrorMessage);
    }

    [Fact]
    public void Version_defaults_to_one_and_is_stored()
    {
        Assert.Equal(1, CreateReady().Version);
        Assert.Equal(3, CreateReady(version: 3).Version);
        Assert.Throws<ArgumentOutOfRangeException>(() => Document.Create(
            Guid.NewGuid(), "a.txt", "b.txt", "hash", "text/plain", ".txt", 1, DocumentType.Other, null, null, Now, version: 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Chunk_cap_must_be_positive(int cap)
    {
        var options = new ChunkingOptions { MaxChunksPerDocument = cap };

        Assert.Throws<InvalidOperationException>(options.Validate);
    }

    [Fact]
    public void Chunk_cap_defaults_to_two_thousand()
    {
        Assert.Equal(2000, new ChunkingOptions().MaxChunksPerDocument);
        new ChunkingOptions().Validate();
    }
}
