namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Embeddings;

public sealed class ContextHeaderBuilderTests
{
    [Theory]
    [InlineData("lease.pdf", "Other", "lease")]
    [InlineData("lease.pdf", "Lease", "lease (Lease)")]
    [InlineData("2024 tax return.PDF", "Tax", "2024 tax return (Tax)")]
    [InlineData("no-extension", "other", "no-extension")]
    [InlineData("   .txt", "Other", "Untitled")]
    public void BuildDocumentTitle_UsesFileNameAndType(string fileName, string docType, string expected)
    {
        Assert.Equal(expected, ContextHeaderBuilder.BuildDocumentTitle(fileName, docType));
    }

    [Theory]
    [InlineData("Lease Agreement", null, "Lease Agreement")]
    [InlineData("Lease Agreement", "", "Lease Agreement")]
    [InlineData("Lease Agreement", "Clause 12", "Lease Agreement › Clause 12")]
    [InlineData("Lease Agreement", "Lease Agreement › Clause 12", "Lease Agreement › Clause 12")]
    [InlineData("lease (Lease)", "Lease Agreement › Clause 1", "lease (Lease) › Lease Agreement › Clause 1")]
    [InlineData("Lease  Agreement", "Clause   12", "Lease Agreement › Clause 12")]
    [InlineData("LeaseAgreement", "LeaseAgreementX", "LeaseAgreement › LeaseAgreementX")]
    public void Build_JoinsTitleAndSectionPath(string title, string? path, string expected)
    {
        Assert.Equal(expected, ContextHeaderBuilder.Build(title, path));
    }

    [Fact]
    public void Build_LongHeader_IsCutAtMaxLengthWithoutBreakingSurrogates()
    {
        var title = "Title";
        var path = new string('a', 1020) + "\U0001F600";

        var header = ContextHeaderBuilder.Build(title, path);

        Assert.True(header.Length <= ContextHeaderBuilder.MaxLength);
        Assert.EndsWith("a", header);
    }
}
