namespace PrivateRag.Infrastructure.Tests;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Embeddings;
using PrivateRag.Infrastructure.Search;
using PrivateRag.TestSupport;

/// <summary>Work item 3.2: the query is embedded for retrieval, provider failures fall back (ADR-0009, D5).</summary>
public sealed class QueryEmbedderTests
{
    private static QueryEmbedder Create(EmbeddingOptions options, IEmbeddingModel? model = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(Options.Create(options));
        if (model is not null)
        {
            services.AddSingleton(model);
        }

        return new QueryEmbedder(services.BuildServiceProvider().GetRequiredService<IOptions<EmbeddingOptions>>(), services.BuildServiceProvider());
    }

    private static EmbeddingOptions Enabled() => new() { Enabled = true, Provider = EmbeddingOptions.OllamaProvider, Model = "bge-m3" };

    [Fact]
    public async Task Disabled_embedding_returns_disabled_without_calling_a_model()
    {
        var model = new FakeEmbeddingModel();
        var embedder = Create(new EmbeddingOptions { Enabled = false }, model);

        Assert.False(embedder.IsEnabled);
        Assert.Equal(QueryEmbeddingStatus.Disabled, (await embedder.TryEmbedAsync("rent")).Status);
        Assert.Equal(0, model.CallCount);
    }

    [Fact]
    public async Task Query_is_embedded_with_the_query_purpose()
    {
        var model = new FakeEmbeddingModel();
        var embedder = Create(Enabled(), model);

        var result = await embedder.TryEmbedAsync("how much is the monthly rent");

        Assert.True(result.IsSuccess);
        Assert.Equal(EmbeddingPurpose.Query, model.Purposes.Single());
        Assert.Equal(["how much is the monthly rent"], model.Batches.Single());
        Assert.Equal(model.Embed("how much is the monthly rent"), result.Vector);
        Assert.Equal("bge-m3", embedder.ModelId);
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(TaskCanceledException))]
    public async Task Provider_failures_become_unavailable(Type exceptionType)
    {
        var model = new FakeEmbeddingModel
        {
            FailOnCall = _ => (Exception)Activator.CreateInstance(exceptionType)!
        };
        var embedder = Create(Enabled(), model);

        Assert.Equal(QueryEmbeddingStatus.Unavailable, (await embedder.TryEmbedAsync("rent")).Status);
    }

    [Fact]
    public async Task Provider_exception_is_unavailable_with_its_message()
    {
        var model = new FakeEmbeddingModel
        {
            FailOnCall = _ => new EmbeddingProviderException("Ollama is not reachable.", isTransient: true)
        };

        Assert.Equal(QueryEmbeddingStatus.Unavailable, (await Create(Enabled(), model).TryEmbedAsync("rent")).Status);
    }

    [Fact]
    public async Task A_vector_of_the_wrong_size_is_unusable()
    {
        var model = new FakeEmbeddingModel(dimensions: 512);
        var embedder = Create(Enabled(), model);

        Assert.Equal(QueryEmbeddingStatus.Unavailable, (await embedder.TryEmbedAsync("rent")).Status);
    }

    [Fact]
    public async Task Without_a_registered_model_the_query_is_unavailable()
    {
        Assert.Equal(QueryEmbeddingStatus.Unavailable, (await Create(Enabled()).TryEmbedAsync("rent")).Status);
    }

    [Fact]
    public async Task Caller_cancellation_propagates()
    {
        var model = new FakeEmbeddingModel { Delay = TimeSpan.FromSeconds(30) };
        var embedder = Create(Enabled(), model);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => embedder.TryEmbedAsync("rent", cts.Token));
    }

    [Fact]
    public async Task Empty_query_is_a_programming_error()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Create(Enabled()).TryEmbedAsync(" "));
    }
}
