namespace PrivateRag.Infrastructure.Tests;

using PrivateRag.Application.Embeddings;
using PrivateRag.Infrastructure.Embeddings;

/// <summary>Real bge-m3 through a local Ollama (work item 8.3). Skipped unless PRIVATERAG_OLLAMA_TEST=1.</summary>
public sealed class OllamaLiveTests
{
    [Fact]
    public async Task Live_BgeM3_ReturnsDeterministicNormalisedVectorsThatRankRelatedTextHigher()
    {
        if (Environment.GetEnvironmentVariable("PRIVATERAG_OLLAMA_TEST") != "1")
        {
            // Opt-in only: needs a running Ollama with bge-m3 (work item 8.3; CI skips it).
            return;
        }

        var endpoint = Environment.GetEnvironmentVariable("PRIVATERAG_OLLAMA_ENDPOINT") ?? "http://localhost:11434";
        var model = new OllamaEmbeddingModel(
            new EmbeddingOptions { Enabled = true, Model = "bge-m3", Dimensions = 1024, Endpoint = endpoint, BatchSize = 2 },
            new HttpClient { Timeout = TimeSpan.FromMinutes(5) });

        const string rent = "The tenant shall pay the monthly rent on the first day of each month.";
        const string electricity = "Your electricity invoice for March totals 84 dollars.";
        var query = "When is rent due?";

        var documents = await model.EmbedAsync([rent, electricity], EmbeddingPurpose.Document);
        var queryVector = Assert.Single(await model.EmbedAsync([query], EmbeddingPurpose.Query));
        var again = Assert.Single(await model.EmbedAsync([rent], EmbeddingPurpose.Document));

        Assert.Equal(2, documents.Count);
        Assert.All(documents, vector => Assert.Equal(1024, vector.Length));
        Assert.All(documents, vector => Assert.Equal(1.0, Norm(vector), precision: 2));
        Assert.Equal(documents[0], again);

        Assert.True(Cosine(queryVector, documents[0]) > Cosine(queryVector, documents[1]) + 0.05,
            $"rent similarity {Cosine(queryVector, documents[0]):F3} should exceed electricity {Cosine(queryVector, documents[1]):F3}");
    }

    private static double Norm(float[] vector) => Math.Sqrt(vector.Sum(value => (double)value * value));

    private static double Cosine(float[] a, float[] b)
    {
        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += (double)a[i] * b[i];
            normA += (double)a[i] * a[i];
            normB += (double)b[i] * b[i];
        }

        return dot / Math.Sqrt(normA * normB);
    }
}
