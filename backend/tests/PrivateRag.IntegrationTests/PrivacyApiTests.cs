namespace PrivateRag.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using PrivateRag.Api;

/// <summary>Privacy hardening (ADR-0015): status endpoint, per-document cloud consent, skipped cloud embedding.</summary>
[Collection(ApiCollection.Name)]
public sealed class PrivacyApiTests
{
    /// <summary>Identical content is deduplicated by content hash, so every upload gets a unique word.</summary>
    private static string Unique(string text) => text + "\n\n" + Guid.NewGuid().ToString("N");

    private static readonly string Text =
        "# Lease Agreement\n\n## Clause 1. Term\n\n" + string.Concat(Enumerable.Repeat("The quick brown fox jumps over the lazy dog. ", 90));

    private readonly ApiFixture _fixture;

    public PrivacyApiTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task PrivacyStatus_ReportsLocalOnlyAndLocalEndpoints()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var status = await client.GetFromJsonAsync<JsonElement>("/api/system/privacy-status");

        Assert.Equal("LocalOnly", status.GetProperty("mode").GetString());
        Assert.True(status.GetProperty("localOnly").GetBoolean());
        Assert.True(status.GetProperty("embeddingEndpointLocal").GetBoolean());
        Assert.True(status.GetProperty("chatEndpointLocal").GetBoolean());
        Assert.False(status.GetProperty("cloudEmbeddingUsed").GetBoolean());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("message").ValueKind);
    }

    [Fact]
    public async Task Upload_CloudAllowed_DefaultsToFalseAndIsStored()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();

        var withoutConsent = await TestApi.UploadAsync(client, "plain.txt", Unique(Text), ("docType", "Lease"));
        Assert.Equal(HttpStatusCode.Accepted, withoutConsent.StatusCode);
        var id = (await withoutConsent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.False((await TestApi.WaitForStatusAsync(client, id, "Ready")).GetProperty("cloudAllowed").GetBoolean());

        var withConsent = await TestApi.UploadAsync(client, "shared.txt", Unique(Text), ("docType", "Lease"), ("cloudAllowed", "true"));
        Assert.Equal(HttpStatusCode.Accepted, withConsent.StatusCode);
        var sharedId = (await withConsent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.True((await TestApi.WaitForStatusAsync(client, sharedId, "Ready")).GetProperty("cloudAllowed").GetBoolean());
    }

    [Fact]
    public async Task CloudEmbedding_IsSkippedWithoutConsentOrForRestrictedTypes()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var api = _fixture.CreateApiWithCloudEmbedding();
        using var client = api.CreateClient();

        var status = await client.GetFromJsonAsync<JsonElement>("/api/system/privacy-status");
        Assert.Equal("AllowCloud", status.GetProperty("mode").GetString());
        Assert.True(status.GetProperty("cloudEmbeddingUsed").GetBoolean());

        // No consent: keyword-only, the document still becomes Ready.
        var plain = await UploadAsync(client, "no-consent.txt", "Lease");
        var plainDoc = await TestApi.WaitForStatusAsync(client, plain, "Ready");
        Assert.True(plainDoc.GetProperty("chunkCount").GetInt32() > 0);
        Assert.Equal(0, plainDoc.GetProperty("embeddedChunkCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, plainDoc.GetProperty("embeddingModel").ValueKind);

        // Restricted type with consent: still skipped.
        var medical = await UploadAsync(client, "medical.txt", "Medical", ("cloudAllowed", "true"));
        var medicalDoc = await TestApi.WaitForStatusAsync(client, medical, "Ready");
        Assert.Equal(0, medicalDoc.GetProperty("embeddedChunkCount").GetInt32());

        // Consent on a non-restricted type: vectors are created.
        var shared = await UploadAsync(client, "shared.txt", "Lease", ("cloudAllowed", "true"));
        var sharedDoc = await TestApi.WaitForStatusAsync(client, shared, "Ready");
        Assert.True(sharedDoc.GetProperty("embeddedChunkCount").GetInt32() > 0);
        Assert.Equal(_fixture.Embedding.ModelId, sharedDoc.GetProperty("embeddingModel").GetString());

        // The keyword side still finds the skipped document.
        var searchResponse = await client.PostAsJsonAsync("/api/search", new { query = "quick brown fox" });
        searchResponse.EnsureSuccessStatusCode();
        var search = await searchResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(search.GetProperty("results").EnumerateArray(), r => r.GetProperty("documentId").GetGuid() == plain);

        // Status counts the skipped documents.
        var after = await client.GetFromJsonAsync<JsonElement>("/api/system/privacy-status");
        Assert.True(after.GetProperty("documentsWithoutVectors").GetInt32() >= 2);
    }

    private static async Task<Guid> UploadAsync(HttpClient client, string fileName, string docType, params (string, string)[] extra)
    {
        var fields = new List<(string, string)> { ("docType", docType) };
        fields.AddRange(extra);
        var response = await TestApi.UploadAsync(client, fileName, Unique(Text), [.. fields]);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }
}
