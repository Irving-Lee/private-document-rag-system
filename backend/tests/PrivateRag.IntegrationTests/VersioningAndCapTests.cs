namespace PrivateRag.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

/// <summary>
/// Vault §5.2 / §6.2 "very large files" (ADR-0018): a new upload with the same file name supersedes
/// the previous version (its chunks are never searched again), and a per-document chunk cap reports
/// truncation through the document warning.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class VersioningAndCapTests
{
    private readonly ApiFixture _fixture;

    public VersioningAndCapTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    private static async Task<Guid> UploadAndGetIdAsync(HttpClient client, string fileName, string text)
    {
        var response = await TestApi.UploadAsync(client, fileName, text);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task New_upload_with_the_same_name_supersedes_the_old_version()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var name = $"tenancy-{Guid.NewGuid():N}.md";
        var oldWord = "zygomorphic" + Guid.NewGuid().ToString("N")[..8];
        var newWord = "quixotic" + Guid.NewGuid().ToString("N")[..8];

        var v1 = await UploadAndGetIdAsync(client, name, $"# Tenancy\n\nThe flat is painted {oldWord}.\n");
        var v1Doc = await TestApi.WaitForStatusAsync(client, v1, "Ready");
        Assert.Equal(1, v1Doc.GetProperty("version").GetInt32());
        Assert.Equal(JsonValueKind.Null, v1Doc.GetProperty("supersededById").ValueKind);

        var v2 = await UploadAndGetIdAsync(client, name, $"# Tenancy\n\nThe flat is painted {newWord}.\n");
        var v2Doc = await TestApi.WaitForStatusAsync(client, v2, "Ready");

        Assert.Equal(2, v2Doc.GetProperty("version").GetInt32());

        var v1After = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{v1}");
        Assert.Equal("Superseded", v1After.GetProperty("status").GetString());
        Assert.Equal(v2, v1After.GetProperty("supersededById").GetGuid());

        // The old version is terminal: no reindex (409).
        var reindex = await client.PostAsync($"/api/documents/{v1}/reindex", content: null);
        Assert.Equal(HttpStatusCode.Conflict, reindex.StatusCode);

        // Only the new version is searched.
        var search = await client.PostAsJsonAsync("/api/search", new { query = oldWord }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        search.EnsureSuccessStatusCode();
        Assert.DoesNotContain(v1.ToString(), (await search.Content.ReadFromJsonAsync<JsonElement>()).GetRawText());

        search = await client.PostAsJsonAsync("/api/search", new { query = newWord }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        search.EnsureSuccessStatusCode();
        Assert.Contains(v2.ToString(), (await search.Content.ReadFromJsonAsync<JsonElement>()).GetRawText());

        // Uploading v1's bytes again is still a duplicate of the stored file, not a new version.
        var again = await TestApi.UploadAsync(client, name, $"# Tenancy\n\nThe flat is painted {oldWord}.\n");
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(v1, (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Large_file_is_capped_and_the_warning_says_so()
    {
        if (!_fixture.Available)
        {
            return;
        }

        await using var api = _fixture.CreateApiWithChunkCap(maxChunksPerDocument: 2);
        using var client = api.CreateClient();

        // Each paragraph is far larger than Chunking:TargetSize, so every paragraph needs several chunks.
        var text = new StringBuilder("# Long manual\n\n");
        for (var i = 0; i < 6; i++)
        {
            text.Append("## Section ").Append(i).Append("\n\n")
                .Append(string.Join(' ', Enumerable.Repeat($"paragraph{i}token", 300))).Append("\n\n");
        }

        var id = await UploadAndGetIdAsync(client, $"long-{Guid.NewGuid():N}.md", text.ToString());
        var document = await TestApi.WaitForStatusAsync(client, id, "Ready");

        Assert.Equal(2, document.GetProperty("chunkCount").GetInt32());
        var warning = document.GetProperty("warning").GetString();
        Assert.Contains("Only the first 2 chunks were indexed", warning);
        Assert.Contains("Chunking:MaxChunksPerDocument", warning);
    }

    [Fact]
    public async Task File_that_ends_exactly_at_the_cap_is_not_reported_as_truncated()
    {
        if (!_fixture.Available)
        {
            return;
        }

        // First upload one paragraph to learn its natural chunk count with the default settings.
        using var client = _fixture.CreateClient();
        var paragraph = "# Manual\n\n" + string.Join(' ', Enumerable.Repeat("calibratedword", 900));
        var probe = await UploadAndGetIdAsync(client, $"probe-{Guid.NewGuid():N}.md", paragraph + $"\n\nRef {Guid.NewGuid():N}\n");
        var probeDoc = await TestApi.WaitForStatusAsync(client, probe, "Ready");
        var naturalChunks = probeDoc.GetProperty("chunkCount").GetInt32();
        Assert.True(naturalChunks >= 1);

        // Same paragraph plus a different short reference line, so it is not a duplicate of the probe.
        await using var api = _fixture.CreateApiWithChunkCap(maxChunksPerDocument: naturalChunks);
        using var capped = api.CreateClient();
        var id = await UploadAndGetIdAsync(capped, $"exact-{Guid.NewGuid():N}.md", paragraph + $"\n\nRef {Guid.NewGuid():N}\n");
        var document = await TestApi.WaitForStatusAsync(capped, id, "Ready");

        Assert.Equal(naturalChunks, document.GetProperty("chunkCount").GetInt32());
        Assert.Null(document.GetProperty("warning").GetString());
    }
}
