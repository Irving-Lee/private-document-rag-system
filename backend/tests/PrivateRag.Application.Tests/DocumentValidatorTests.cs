namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Configuration;
using PrivateRag.Application.Documents;

public sealed class DocumentValidatorTests
{
    private readonly DocumentStorageOptions _options = new();

    [Theory]
    [InlineData("notes.txt")]
    [InlineData("README.MD")]
    [InlineData("lease-2025.pdf")]
    public void Validate_SupportedFile_ReturnsNull(string fileName)
    {
        Assert.Null(DocumentValidator.Validate(fileName, 1024, _options));
    }

    [Theory]
    [InlineData(null, 1024, "file is required")]
    [InlineData("  ", 1024, "file is required")]
    [InlineData("virus.exe", 1024, "Unsupported file type")]
    [InlineData("noextension", 1024, "Unsupported file type")]
    [InlineData("empty.txt", 0, "empty")]
    [InlineData("huge.txt", 10L * 1024 * 1024 + 1, "too large")]
    public void Validate_InvalidInput_ReturnsMessage(string? fileName, long size, string expectedFragment)
    {
        var result = DocumentValidator.Validate(fileName, size, _options);

        Assert.NotNull(result);
        Assert.Contains(expectedFragment, result, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Validate_FileNameLongerThan255Characters_ReturnsMessage()
    {
        // Regression test: a 600-character file name used to cause a database
        // error and HTTP 500 instead of a validation message.
        var fileName = new string('L', 600) + ".txt";

        var result = DocumentValidator.Validate(fileName, 100, _options);

        Assert.NotNull(result);
        Assert.Contains("too long", result);
    }

    [Fact]
    public void Validate_FileNameOfExactly255Characters_IsAllowed()
    {
        var fileName = new string('L', 251) + ".txt";

        Assert.Null(DocumentValidator.Validate(fileName, 100, _options));
    }

    [Fact]
    public void Validate_OversizedFile_MessageUsesConfiguredLimit()
    {
        _options.MaxFileSizeBytes = 2 * 1024 * 1024;

        var result = DocumentValidator.Validate("notes.txt", 3 * 1024 * 1024, _options);

        Assert.NotNull(result);
        Assert.Contains("2 MB", result);
    }
}
