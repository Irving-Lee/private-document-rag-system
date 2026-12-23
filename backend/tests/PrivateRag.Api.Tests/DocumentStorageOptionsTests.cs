namespace PrivateRag.Api.Tests;

using Microsoft.Extensions.Configuration;
using PrivateRag.Application.Configuration;

public sealed class DocumentStorageOptionsTests
{
    [Fact]
    public void Binder_Does_Not_Duplicate_Default_Extensions()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DocumentStorage:MaxFileSizeBytes"] = "1024",
                ["DocumentStorage:AllowedExtensions:0"] = ".txt",
                ["DocumentStorage:AllowedExtensions:1"] = ".md",
                ["DocumentStorage:AllowedExtensions:2"] = ".pdf",
            })
            .Build();

        var options = configuration.GetSection(DocumentStorageOptions.SectionName).Get<DocumentStorageOptions>();

        Assert.NotNull(options);
        Assert.Equal(1024, options.MaxFileSizeBytes);
        // The binder appends to the defaults (txt, md, pdf, docx, png, jpg, jpeg); duplicates are removed.
        Assert.Equal([".txt", ".md", ".pdf", ".docx", ".png", ".jpg", ".jpeg"], options.AllowedExtensions);
    }

    [Fact]
    public void AllowedExtensions_Are_Lowercased_And_Deduplicated()
    {
        var options = new DocumentStorageOptions { AllowedExtensions = [".TXT", ".txt", ".PDF"] };

        Assert.Equal([".txt", ".pdf"], options.AllowedExtensions);
    }
}
