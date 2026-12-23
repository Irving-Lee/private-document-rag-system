namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Chat;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.Embeddings;
using PrivateRag.Application.Privacy;
using PrivateRag.Domain.Enums;

/// <summary>Privacy mode rules of ADR-0015 (Vault section 8.1).</summary>
public sealed class PrivacyPolicyTests
{
    [Theory]
    [InlineData("http://localhost:11434", true)]
    [InlineData("http://127.0.0.1:11434", true)]
    [InlineData("http://127.8.0.1:5000", true)]
    [InlineData("http://[::1]:11434", true)]
    [InlineData("https://generativelanguage.googleapis.com", false)]
    [InlineData("http://192.168.1.20:11434", false)]
    [InlineData("http://ollama.lan:11434", false)]
    [InlineData("not a url", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void IsLocalEndpoint_AcceptsOnlyLoopbackHttpEndpoints(string? endpoint, bool expected) =>
        Assert.Equal(expected, PrivacyPolicy.IsLocalEndpoint(endpoint));

    [Theory]
    [InlineData(DocumentType.Medical, true)]
    [InlineData(DocumentType.Tax, true)]
    [InlineData(DocumentType.Lease, false)]
    [InlineData(DocumentType.Other, false)]
    public void RestrictedTypesAreMedicalAndTax(DocumentType docType, bool expected) =>
        Assert.Equal(expected, PrivacyPolicy.IsRestricted(docType));

    [Theory]
    [InlineData(PrivacyMode.LocalOnly, DocumentType.Lease, true, false)]
    [InlineData(PrivacyMode.LocalOnly, DocumentType.Lease, false, false)]
    [InlineData(PrivacyMode.AllowCloud, DocumentType.Lease, false, false)]
    [InlineData(PrivacyMode.AllowCloud, DocumentType.Lease, true, true)]
    [InlineData(PrivacyMode.AllowCloud, DocumentType.Medical, true, false)]
    [InlineData(PrivacyMode.AllowCloud, DocumentType.Tax, true, false)]
    public void MaySendToCloud_NeedsAllowCloudModeConsentAndANonRestrictedType(
        PrivacyMode mode, DocumentType docType, bool allowsCloud, bool expected) =>
        Assert.Equal(expected, PrivacyPolicy.MaySendToCloud(mode, docType, allowsCloud));

    [Fact]
    public void StartupProblem_LocalOnly_DefaultConfigurationIsFine()
    {
        var problem = PrivacyPolicy.StartupProblem(PrivacyMode.LocalOnly, new EmbeddingOptions { Enabled = true }, new ChatOptions());
        Assert.Null(problem);
    }

    [Fact]
    public void StartupProblem_LocalOnly_RejectsGeminiProvider()
    {
        var problem = PrivacyPolicy.StartupProblem(
            PrivacyMode.LocalOnly,
            new EmbeddingOptions { Enabled = true, Provider = EmbeddingOptions.GeminiProvider, Model = "gemini-embedding-001" },
            new ChatOptions());

        Assert.NotNull(problem);
        Assert.Contains("AllowCloud", problem);
    }

    [Fact]
    public void StartupProblem_LocalOnly_RejectsNonLoopbackEmbeddingEndpoint()
    {
        var problem = PrivacyPolicy.StartupProblem(
            PrivacyMode.LocalOnly,
            new EmbeddingOptions { Enabled = true, Endpoint = "http://gpu-box.lan:11434" },
            new ChatOptions());

        Assert.NotNull(problem);
        Assert.Contains("Embedding:Endpoint", problem);
    }

    [Fact]
    public void StartupProblem_LocalOnly_IgnoresEmbeddingEndpointWhenEmbeddingIsDisabled()
    {
        var problem = PrivacyPolicy.StartupProblem(
            PrivacyMode.LocalOnly,
            new EmbeddingOptions { Enabled = false, Provider = EmbeddingOptions.GeminiProvider, Endpoint = "https://example.com" },
            new ChatOptions());

        Assert.Null(problem);
    }

    [Fact]
    public void StartupProblem_LocalOnly_RejectsNonLoopbackChatEndpoint()
    {
        var problem = PrivacyPolicy.StartupProblem(PrivacyMode.LocalOnly, new EmbeddingOptions(), new ChatOptions { Endpoint = "https://api.openai.com/v1" });

        Assert.NotNull(problem);
        Assert.Contains("Chat:Endpoint", problem);
    }

    [Fact]
    public void StartupProblem_AllowCloud_AcceptsRemoteProviders()
    {
        var problem = PrivacyPolicy.StartupProblem(
            PrivacyMode.AllowCloud,
            new EmbeddingOptions { Enabled = true, Provider = EmbeddingOptions.GeminiProvider },
            new ChatOptions { Endpoint = "https://api.openai.com/v1" });

        Assert.Null(problem);
    }

    [Fact]
    public void AnswersAreLocal_FollowsTheChatEndpoint() =>
        Assert.True(PrivacyPolicy.AnswersAreLocal(new ChatOptions()));
}
