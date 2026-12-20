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
public sealed class IngestionEndToEndTests : IClassFixture<ApiFixture>
{
    private static readonly TimeSpan IngestionTimeout = TimeSpan.FromSeconds(60);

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

        var response = await UploadAsync(client, "notes.txt", text, ("docType", "Lease"), ("tags", "2025, draft"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal("Lease", created.GetProperty("docType").GetString());
        Assert.Equal(2, created.GetProperty("tags").GetArrayLength());

        var document = await WaitForStatusAsync(client, id, "Ready");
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

        var response = await UploadAsync(client, "emoji.txt", text);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        await WaitForStatusAsync(client, id, "Ready");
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

        var first = await UploadAsync(client, "a.txt", text);
        var second = await UploadAsync(client, "renamed-copy.txt", text);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        var firstId = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var secondId = (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(firstId, secondId);
    }

    [Fact]
    public async Task UploadCorruptPdf_IsMarkedFailedAndCanBeReindexed()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var bytes = new byte[2048];
        Random.Shared.NextBytes(bytes);

        var response = await UploadAsync(client, "broken.pdf", bytes);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var document = await WaitForStatusAsync(client, id, "Failed");
        Assert.False(string.IsNullOrWhiteSpace(document.GetProperty("errorMessage").GetString()));

        var reindex = await client.PostAsync($"/api/documents/{id}/reindex", null);
        Assert.Equal(HttpStatusCode.Accepted, reindex.StatusCode);

        await WaitForStatusAsync(client, id, "Failed");
    }

    [Fact]
    public async Task UploadOversizedOrUnsupportedFile_Returns400ProblemDetails()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();

        var unsupported = await UploadAsync(client, "tool.exe", "binary");
        Assert.Equal(HttpStatusCode.BadRequest, unsupported.StatusCode);

        var tooLarge = await UploadAsync(client, "big.txt", new byte[10 * 1024 * 1024 + 1]);
        Assert.Equal(HttpStatusCode.BadRequest, tooLarge.StatusCode);

        var longName = await UploadAsync(client, new string('L', 600) + ".txt", "content");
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
        var response = await UploadAsync(client, "race.txt", "Some text " + Guid.NewGuid());
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var reindex = await client.PostAsync($"/api/documents/{id}/reindex", null);

        // Either the document is still queued (409) or already ready (202).
        Assert.True(reindex.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Accepted);

        await WaitForStatusAsync(client, id, "Ready");
    }

    [Fact]
    public async Task DeleteDocument_RemovesRowsAndStoredFile()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var response = await UploadAsync(client, "to-delete.txt", "Delete me " + Guid.NewGuid());
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await WaitForStatusAsync(client, id, "Ready");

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

    private static async Task<HttpResponseMessage> UploadAsync(
        HttpClient client,
        string fileName,
        string text,
        params (string Name, string Value)[] fields) =>
        await UploadAsync(client, fileName, System.Text.Encoding.UTF8.GetBytes(text), fields);

    private static async Task<HttpResponseMessage> UploadAsync(
        HttpClient client,
        string fileName,
        byte[] content,
        params (string Name, string Value)[] fields)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);

        foreach (var (name, value) in fields)
        {
            form.Add(new StringContent(value), name);
        }

        return await client.PostAsync("/api/documents", form);
    }

    private static async Task<JsonElement> WaitForStatusAsync(HttpClient client, Guid id, string expected)
    {
        var deadline = DateTime.UtcNow + IngestionTimeout;

        while (DateTime.UtcNow < deadline)
        {
            var document = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}");
            var status = document.GetProperty("status").GetString();

            if (status == expected)
            {
                return document;
            }

            if (status is "Failed" or "Quarantined" && expected != status)
            {
                Assert.Fail($"Document {id} ended as {status} while waiting for {expected}.");
            }

            await Task.Delay(200);
        }

        Assert.Fail($"Document {id} did not reach {expected} within {IngestionTimeout}.");
        return default;
    }
}
