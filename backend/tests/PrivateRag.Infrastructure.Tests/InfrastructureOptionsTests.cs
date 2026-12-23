namespace PrivateRag.Infrastructure.Tests;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Chunks;
using PrivateRag.Application.Configuration;
using PrivateRag.Infrastructure;

/// <summary>AddInfrastructure must bind the options every host needs, not only the API (found in Phase 8: the evaluation runner ignored Chunking).</summary>
public sealed class InfrastructureOptionsTests
{
    [Fact]
    public void AddInfrastructure_BindsChunkingAndStorageOptions()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=unused;Username=unused;Password=unused",
            ["Chunking:TargetSize"] = "600",
            ["Chunking:MaxSize"] = "800",
            ["Chunking:MinSize"] = "300",
            ["Chunking:OverlapSize"] = "100",
            ["DocumentStorage:BasePath"] = "/tmp/eval-storage",
            ["Ocr:RenderDpi"] = "150",
            ["Ocr:LowConfidenceThreshold"] = "55",
            ["Encryption:MasterKey"] = "dmF1bHQtY2ktdGVzdC1rZXktMDAwMDAwMDAwMDAwMDA=",
        }).Build());

        using var provider = services.BuildServiceProvider();
        var chunking = provider.GetRequiredService<IOptions<ChunkingOptions>>().Value;
        Assert.Equal((600, 800, 300, 100), (chunking.TargetSize, chunking.MaxSize, chunking.MinSize, chunking.OverlapSize));
        Assert.Equal("/tmp/eval-storage", provider.GetRequiredService<IOptions<DocumentStorageOptions>>().Value.BasePath);
        var ocr = provider.GetRequiredService<IOptions<OcrOptions>>().Value;
        Assert.Equal((150, 55.0), (ocr.RenderDpi, ocr.LowConfidenceThreshold));
    }

    [Fact]
    public void AddInfrastructure_EncryptionEnabledWithoutKey_FailsAtStartup()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var exception = Assert.Throws<InvalidOperationException>(() => services.AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=unused;Username=unused;Password=unused",
        }).Build()));

        Assert.Contains("Encryption:MasterKey", exception.Message);
    }

    [Fact]
    public void AddInfrastructure_EncryptionDisabled_NeedsNoKey()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        services.AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=unused;Username=unused;Password=unused",
            ["Encryption:Enabled"] = "false",
        }).Build());

        using var provider = services.BuildServiceProvider();
        Assert.False(provider.GetRequiredService<IOptions<EncryptionOptions>>().Value.Enabled);
    }
}
