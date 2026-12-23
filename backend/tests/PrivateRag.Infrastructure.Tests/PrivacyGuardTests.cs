namespace PrivateRag.Infrastructure.Tests;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.Embeddings;
using PrivateRag.Infrastructure.Embeddings;
using PrivateRag.Infrastructure.Privacy;

/// <summary>Defence in depth for LocalOnly mode (ADR-0015): startup check and the Gemini adapter guard.</summary>
public sealed class PrivacyGuardTests
{
    private static PrivacyStartupValidator Validator(PrivacyMode mode, EmbeddingOptions? embedding = null, ChatOptions? chat = null) =>
        new(Options.Create(new PrivacyOptions { Mode = mode }), Options.Create(embedding ?? new EmbeddingOptions()), Options.Create(chat ?? new ChatOptions()));

    [Fact]
    public async Task Validator_LocalOnly_DefaultConfigurationStarts()
    {
        await Validator(PrivacyMode.LocalOnly).StartAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Validator_LocalOnly_RefusesToStartWithGemini()
    {
        var validator = Validator(PrivacyMode.LocalOnly, new EmbeddingOptions { Enabled = true, Provider = EmbeddingOptions.GeminiProvider });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => validator.StartAsync(CancellationToken.None));
        Assert.Contains("LocalOnly", exception.Message);
    }

    [Fact]
    public async Task Validator_LocalOnly_RefusesToStartWithRemoteChat()
    {
        var validator = Validator(PrivacyMode.LocalOnly, chat: new ChatOptions { Endpoint = "http://10.0.0.5:8000" });

        await Assert.ThrowsAsync<InvalidOperationException>(() => validator.StartAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Validator_RejectsUndefinedMode()
    {
        var validator = Validator((PrivacyMode)7);

        await Assert.ThrowsAsync<InvalidOperationException>(() => validator.StartAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Validator_AllowCloud_AllowsRemoteEndpoints()
    {
        var validator = Validator(
            PrivacyMode.AllowCloud,
            new EmbeddingOptions { Enabled = true, Provider = EmbeddingOptions.GeminiProvider },
            new ChatOptions { Endpoint = "https://api.example.com" });

        await validator.StartAsync(CancellationToken.None);
    }

    [Fact]
    public void GeminiModel_LocalOnly_CannotBeCreated()
    {
        var options = new EmbeddingOptions { Enabled = true, Provider = EmbeddingOptions.GeminiProvider, ApiKey = "k" };
        using var client = new HttpClient();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            new GeminiEmbeddingModel(options, client, Options.Create(new PrivacyOptions { Mode = PrivacyMode.LocalOnly })));

        Assert.Contains("AllowCloud", exception.Message);
    }

    [Fact]
    public void GeminiModel_AllowCloud_IsCreated()
    {
        var options = new EmbeddingOptions { Enabled = true, Provider = EmbeddingOptions.GeminiProvider, ApiKey = "k" };
        using var client = new HttpClient();

        var model = new GeminiEmbeddingModel(options, client, Options.Create(new PrivacyOptions { Mode = PrivacyMode.AllowCloud }));

        Assert.Equal("gemini", model.Provider);
    }

    [Fact]
    public void AddEmbedding_GeminiInLocalOnly_FailsWhenResolved()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddEmbedding(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Embedding:Enabled"] = "true",
            ["Embedding:Provider"] = "gemini",
            ["Embedding:Model"] = "gemini-embedding-001",
            ["Embedding:ApiKey"] = "secret-key",
        }).Build());

        using var provider = services.BuildServiceProvider();

        var exception = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IEmbeddingModel>());
        Assert.Contains("LocalOnly", exception.Message);
    }

    [Fact]
    public void AddEmbedding_GeminiWithAllowCloud_ResolvesGeminiModel()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddEmbedding(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Embedding:Enabled"] = "true",
            ["Embedding:Provider"] = "gemini",
            ["Embedding:Model"] = "gemini-embedding-001",
            ["Embedding:ApiKey"] = "secret-key",
            ["Privacy:Mode"] = "AllowCloud",
        }).Build());

        using var provider = services.BuildServiceProvider();

        Assert.IsType<GeminiEmbeddingModel>(provider.GetRequiredService<IEmbeddingModel>());
    }
}
