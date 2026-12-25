namespace PrivateRag.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

/// <summary>
/// Vault §5.2 / §6.2 (Phase 13, ADR-0017): password-protected and unreadable files end in the terminal
/// Quarantined state with a reason the user can act on; they are never retried by reindex.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class QuarantineTests
{
    private readonly ApiFixture _fixture;

    public QuarantineTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    private static async Task<Guid> UploadAsync(HttpClient client, string fileName, byte[] content)
    {
        var response = await TestApi.UploadAsync(client, fileName, content);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Password_protected_pdf_is_quarantined_with_a_reason_and_cannot_be_reindexed()
    {
        var client = _fixture.CreateClient();
        var pdf = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "TestData", "locked-rent-notice.pdf"));

        var id = await UploadAsync(client, $"locked-{Guid.NewGuid():N}.pdf", pdf);
        var document = await TestApi.WaitForStatusAsync(client, id, "Quarantined");

        Assert.Equal("The document is password-protected. Remove the password and upload it again.",
            document.GetProperty("quarantineReason").GetString());

        // Terminal: a reindex would fail the same way, so the API refuses it (409).
        var reindex = await client.PostAsync($"/api/documents/{id}/reindex", content: null);
        Assert.Equal(HttpStatusCode.Conflict, reindex.StatusCode);

        // The quarantined file is not searchable.
        var search = await client.PostAsJsonAsync("/api/search", new { query = "Synthetic locked notice" }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        search.EnsureSuccessStatusCode();
        var results = await search.Content.ReadFromJsonAsync<JsonElement>();
        Assert.DoesNotContain(id.ToString(), results.GetRawText());
    }

    [Fact]
    public async Task Broken_word_file_is_quarantined_as_unreadable()
    {
        var client = _fixture.CreateClient();
        using var stream = new MemoryStream();
        stream.Write("PK\u0003\u0004 not really a zip package"u8);
        var broken = stream.ToArray();

        var id = await UploadAsync(client, $"broken-{Guid.NewGuid():N}.docx", broken);
        var document = await TestApi.WaitForStatusAsync(client, id, "Quarantined");

        Assert.Contains("could not be read", document.GetProperty("quarantineReason").GetString());
    }
}
