namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Embeddings;

public sealed class EmbeddingOptionsTests
{
    private static EmbeddingOptions Enabled() => new() { Enabled = true };

    [Fact]
    public void Defaults_AreDisabledOllamaBgeM3With1024Dimensions()
    {
        var options = new EmbeddingOptions();

        options.Validate();
        Assert.False(options.Enabled);
        Assert.Equal(("ollama", "bge-m3", 1024), (options.Provider, options.Model, options.Dimensions));
        Assert.Equal("http://localhost:11434", options.ResolveEndpoint());
    }

    [Fact]
    public void Disabled_DoesNotValidateProviderSpecificSettings()
    {
        new EmbeddingOptions { Enabled = false, Provider = "anything", Model = "", Dimensions = 3 }.Validate();
    }

    [Fact]
    public void EnabledOllama_IsValid()
    {
        Enabled().Validate();
    }

    [Fact]
    public void EnabledGemini_NeedsApiKey()
    {
        var options = Enabled();
        options.Provider = "gemini";
        options.Model = "gemini-embedding-001";

        Assert.Contains("ApiKey", Assert.Throws<InvalidOperationException>(options.Validate).Message);

        options.ApiKey = "key";
        options.Validate();
        Assert.Equal("https://generativelanguage.googleapis.com", options.ResolveEndpoint());
    }

    [Theory]
    [InlineData("openai")]
    [InlineData("")]
    public void Enabled_UnsupportedProvider_Throws(string provider)
    {
        var options = Enabled();
        options.Provider = provider;

        Assert.Contains("not supported", Assert.Throws<InvalidOperationException>(options.Validate).Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(768)]
    [InlineData(3072)]
    public void Enabled_WrongDimensions_ThrowsWithColumnHint(int dimensions)
    {
        var options = Enabled();
        options.Dimensions = dimensions;

        Assert.Contains("vector(1024)", Assert.Throws<InvalidOperationException>(options.Validate).Message);
    }

    [Fact]
    public void Enabled_EmptyModel_Throws()
    {
        var options = Enabled();
        options.Model = " ";

        Assert.Throws<InvalidOperationException>(options.Validate);
    }

    [Theory]
    [InlineData(0, 3, 120)]
    [InlineData(257, 3, 120)]
    [InlineData(32, -1, 120)]
    [InlineData(32, 11, 120)]
    [InlineData(32, 3, 0)]
    [InlineData(32, 3, 601)]
    public void Limits_AreEnforced(int batchSize, int maxRetries, int timeoutSeconds)
    {
        var options = new EmbeddingOptions { BatchSize = batchSize, MaxRetries = maxRetries, TimeoutSeconds = timeoutSeconds };

        Assert.Throws<InvalidOperationException>(options.Validate);
    }

    [Theory]
    [InlineData("ftp://host")]
    [InlineData("not a url")]
    public void Enabled_InvalidEndpoint_Throws(string endpoint)
    {
        var options = Enabled();
        options.Endpoint = endpoint;

        Assert.Contains("http(s)", Assert.Throws<InvalidOperationException>(options.Validate).Message);
    }

    [Fact]
    public void ResolveEndpoint_TrimsTrailingSlash()
    {
        Assert.Equal("http://gpu-box:11434", new EmbeddingOptions { Endpoint = " http://gpu-box:11434/ " }.ResolveEndpoint());
    }
}
