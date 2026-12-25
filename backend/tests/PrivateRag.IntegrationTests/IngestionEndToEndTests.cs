namespace PrivateRag.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PrivateRag.Infrastructure.Persistence;

/// <summary>
/// Drives the real pipeline: HTTP upload -> channel -> worker -> PostgreSQL.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class IngestionEndToEndTests
{
    private readonly ApiFixture _fixture;

    public IngestionEndToEndTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task UploadTextFile_IsIngestedWithChunksAndPages()
    {
        if (!_fixture.Available)
        {
            return; // Docker not available (e.g. local run without Docker).
        }

        using var client = _fixture.CreateClient();
        var text = "# Lease Agreement\n\n## Clause 1. Term\n\n"
            + string.Concat(Enumerable.Repeat("The quick brown fox jumps over the lazy dog. ", 90));

        var response = await TestApi.UploadAsync(client, "notes.txt", text, ("docType", "Lease"), ("tags", "2025, draft"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal("Lease", created.GetProperty("docType").GetString());
        Assert.Equal(2, created.GetProperty("tags").GetArrayLength());

        var document = await TestApi.WaitForStatusAsync(client, id, "Ready");
        Assert.Equal(1, document.GetProperty("pageCount").GetInt32());
        Assert.Equal(64, document.GetProperty("contentHash").GetString()!.Length);

        var chunks = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}/chunks");
        Assert.Equal(2, chunks.GetProperty("total").GetInt32());

        var items = chunks.GetProperty("items");
        var first = items[0];
        Assert.Equal(0, first.GetProperty("chunkIndex").GetInt32());
        Assert.Equal(0, first.GetProperty("startOffset").GetInt32());
        Assert.Equal(1, first.GetProperty("pageStart").GetInt32());
        Assert.Equal("Lease Agreement", first.GetProperty("sectionPath").GetString());

        var second = items[1];
        Assert.Equal(1, second.GetProperty("chunkIndex").GetInt32());
        Assert.Equal("Lease Agreement › Clause 1. Term", second.GetProperty("sectionPath").GetString());
        Assert.True(second.GetProperty("endOffset").GetInt32() <= text.Length);
        Assert.InRange(second.GetProperty("startOffset").GetInt32(), first.GetProperty("endOffset").GetInt32() - 200, first.GetProperty("endOffset").GetInt32());

        foreach (var chunk in items.EnumerateArray())
        {
            var length = chunk.GetProperty("characterCount").GetInt32();
            Assert.Equal((length + 3) / 4, chunk.GetProperty("tokenCount").GetInt32());
        }

        var content = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}/content");
        Assert.Equal(1, content.GetProperty("pages").GetArrayLength());
        Assert.Equal(text.Length, content.GetProperty("pages")[0].GetProperty("text").GetString()!.Length);
    }

    [Fact]
    public async Task UploadEmojiAtChunkBoundary_IsIngestedWithoutError()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var text = new string('a', 999) + "\U0001F600" + new string('b', 500);

        var response = await TestApi.UploadAsync(client, "emoji.txt", text);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        await TestApi.WaitForStatusAsync(client, id, "Ready");
    }

    [Fact]
    public async Task UploadSameContentTwice_SecondUploadReturnsExistingDocument()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var text = "Duplicate detection content " + Guid.NewGuid();

        var first = await TestApi.UploadAsync(client, "a.txt", text);
        var second = await TestApi.UploadAsync(client, "renamed-copy.txt", text);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        var firstId = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var secondId = (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(firstId, secondId);
    }

    [Fact]
    public async Task UploadCorruptPdf_IsQuarantinedAndCannotBeReindexed()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var bytes = new byte[2048];
        Random.Shared.NextBytes(bytes);

        var response = await TestApi.UploadAsync(client, "broken.pdf", bytes);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var document = await TestApi.WaitForStatusAsync(client, id, "Quarantined");
        Assert.False(string.IsNullOrWhiteSpace(document.GetProperty("quarantineReason").GetString()));

        // Phase 13 (ADR-0017): Quarantined is terminal, so a reindex is refused instead of failing again.
        var reindex = await client.PostAsync($"/api/documents/{id}/reindex", null);
        Assert.Equal(HttpStatusCode.Conflict, reindex.StatusCode);
    }

    [Fact]
    public async Task UploadOversizedOrUnsupportedFile_Returns400ProblemDetails()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();

        var unsupported = await TestApi.UploadAsync(client, "tool.exe", "binary");
        Assert.Equal(HttpStatusCode.BadRequest, unsupported.StatusCode);

        var tooLarge = await TestApi.UploadAsync(client, "big.txt", new byte[10 * 1024 * 1024 + 1]);
        Assert.Equal(HttpStatusCode.BadRequest, tooLarge.StatusCode);

        var longName = await TestApi.UploadAsync(client, new string('L', 600) + ".txt", "content");
        Assert.Equal(HttpStatusCode.BadRequest, longName.StatusCode);
    }

    [Fact]
    public async Task ReindexWhileTransient_Returns409()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var response = await TestApi.UploadAsync(client, "race.txt", "Some text " + Guid.NewGuid());
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var reindex = await client.PostAsync($"/api/documents/{id}/reindex", null);

        // Either the document is still queued (409) or already ready (202).
        Assert.True(reindex.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Accepted);

        await TestApi.WaitForStatusAsync(client, id, "Ready");
    }

    [Fact]
    public async Task DeleteDocument_RemovesRowsAndStoredFile()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var response = await TestApi.UploadAsync(client, "to-delete.txt", "Delete me " + Guid.NewGuid());
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await TestApi.WaitForStatusAsync(client, id, "Ready");

        string storedFileName;
        using (var scope = _fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.True(await db.DocumentChunks.AnyAsync(c => c.DocumentId == id));
            storedFileName = await db.Documents.Where(d => d.Id == id).Select(d => d.StoredFileName).SingleAsync();
            Assert.True(File.Exists(Path.Combine(_fixture.StoragePath, storedFileName)));
        }

        var delete = await client.DeleteAsync($"/api/documents/{id}");

        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.False(File.Exists(Path.Combine(_fixture.StoragePath, storedFileName)));

        using (var scope = _fixture.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.False(await db.Documents.AnyAsync(d => d.Id == id));
            Assert.False(await db.DocumentPages.AnyAsync(p => p.DocumentId == id));
            Assert.False(await db.DocumentChunks.AnyAsync(c => c.DocumentId == id));
        }

        var missing = await client.GetAsync($"/api/documents/{id}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task UnknownDocumentEndpoints_Return404()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/documents/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/documents/{id}/chunks")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/documents/{id}/reindex", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/documents/{id}")).StatusCode);
    }
}
