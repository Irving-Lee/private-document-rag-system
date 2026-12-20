namespace PrivateRag.Application.Tests;

using PrivateRag.Domain.Entities;

public sealed class EmbeddingEntityTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public void EmbeddingModel_ValidValues_AreStored()
    {
        var model = new EmbeddingModel("bge-m3", "ollama", 1024, "l2", Now);

        Assert.Equal(("bge-m3", "ollama", 1024, "l2"), (model.ModelId, model.Provider, model.Dimensions, model.Normalization));
    }

    [Theory]
    [InlineData("", "ollama", 1024, "l2")]
    [InlineData("model", "", 1024, "l2")]
    [InlineData("model", "ollama", 0, "l2")]
    [InlineData("model", "ollama", 1024, "")]
    public void EmbeddingModel_InvalidValues_Throw(string id, string provider, int dimensions, string normalization)
    {
        Assert.ThrowsAny<ArgumentException>(() => new EmbeddingModel(id, provider, dimensions, normalization, Now));
    }

    [Fact]
    public void ChunkEmbedding_ValidValues_AreCopied()
    {
        var vector = Enumerable.Range(0, 1024).Select(i => i / 1024f).ToArray();

        var embedding = new ChunkEmbedding(Guid.NewGuid(), "bge-m3", vector, Now);
        vector[0] = 99f;

        Assert.Equal(1024, embedding.Dimensions);
        Assert.Equal(0f, embedding.Embedding[0]);
    }

    [Fact]
    public void ChunkEmbedding_InvalidValues_Throw()
    {
        var chunkId = Guid.NewGuid();
        var valid = new float[1024];

        Assert.Throws<ArgumentException>(() => new ChunkEmbedding(Guid.Empty, "m", valid, Now));
        Assert.Throws<ArgumentException>(() => new ChunkEmbedding(chunkId, " ", valid, Now));
        Assert.Throws<ArgumentException>(() => new ChunkEmbedding(chunkId, "m", [], Now));

        var notFinite = (float[])valid.Clone();
        notFinite[5] = float.NaN;
        Assert.Throws<ArgumentException>(() => new ChunkEmbedding(chunkId, "m", notFinite, Now));
    }
}
