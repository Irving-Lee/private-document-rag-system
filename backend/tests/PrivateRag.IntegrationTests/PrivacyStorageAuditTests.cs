namespace PrivateRag.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

/// <summary>M4 (PR B): file encryption on disk, FR-8 audit records and FR-7 complete deletion.</summary>
[Collection(ApiCollection.Name)]
public sealed class PrivacyStorageAuditTests
{
    private readonly ApiFixture _fixture;

    public PrivacyStorageAuditTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    private static string UniqueTag() => "e" + Guid.NewGuid().ToString("N")[..12];

    private static async Task<(Guid Id, string Text)> UploadReadyAsync(HttpClient client, string tag, string fileName = "secret-notes.txt")
    {
        var text = $"# Notes\n\nThe secret code word for reference {tag} is planet{tag}.\n";
        var response = await TestApi.UploadAsync(client, fileName, text, [("tags", tag), ("docType", "Other")]);
        response.EnsureSuccessStatusCode();
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await TestApi.WaitForStatusAsync(client, id, "Ready");
        return (id, text);
    }

    [Fact]
    public async Task StoredFiles_AreEncryptedOnDisk()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var tag = UniqueTag();
        await UploadReadyAsync(client, tag);
        var marker = Encoding.UTF8.GetBytes($"planet{tag}");

        var files = Directory.GetFiles(_fixture.StoragePath);
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var bytes = await File.ReadAllBytesAsync(file);
            Assert.True(bytes.Length >= 5 && Encoding.ASCII.GetString(bytes, 0, 5) == "PRAE1", file);
            Assert.Equal(-1, IndexOf(bytes, marker));
        }

        var status = await client.GetFromJsonAsync<JsonElement>("/api/system/encryption-status");
        Assert.True(status.GetProperty("enabled").GetBoolean());
        Assert.True(status.GetProperty("filesEncryptedCurrentKey").GetInt32() >= 1);
        Assert.Equal(0, status.GetProperty("filesPlaintext").GetInt32());

        var rotation = await client.PostAsync("/api/admin/encryption/rotate", null);
        Assert.Equal(HttpStatusCode.OK, rotation.StatusCode);
        Assert.Equal(0, (await rotation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("failed").GetInt32());
    }

    [Fact]
    public async Task Ask_WritesAuditRecord_AndDeletionScrubsIt()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var tag = UniqueTag();
        var (documentId, _) = await UploadReadyAsync(client, tag);

        _fixture.Chat.Answer = _ => "The code word is given in the notes [1].";
        var ask = await client.PostAsJsonAsync("/api/ask", new { question = $"What is the code word? ({tag})", tags = new[] { tag } });
        Assert.Equal(HttpStatusCode.OK, ask.StatusCode);

        var audit = await client.GetFromJsonAsync<JsonElement>($"/api/audit?take=20&documentId={documentId}");
        Assert.Equal(1, audit.GetProperty("total").GetInt32());
        var entry = audit.GetProperty("items")[0];
        Assert.Equal($"What is the code word? ({tag})", entry.GetProperty("question").GetString());
        Assert.Equal("fake-chat", entry.GetProperty("modelUsed").GetString());
        Assert.False(entry.GetProperty("wasCloudCall").GetBoolean());
        Assert.True(entry.GetProperty("found").GetBoolean());
        Assert.Contains(documentId, entry.GetProperty("documentIds").EnumerateArray().Select(e => e.GetGuid()));
        Assert.NotEmpty(entry.GetProperty("retrievedChunkIds").EnumerateArray());

        var cloudOnly = await client.GetFromJsonAsync<JsonElement>("/api/audit?cloudOnly=true");
        Assert.Equal(0, cloudOnly.GetProperty("total").GetInt32());

        var badPaging = await client.GetAsync("/api/audit?take=1000");
        Assert.Equal(HttpStatusCode.BadRequest, badPaging.StatusCode);

        // FR-7: deleting the document removes it from the audit record (the only document, so the record goes).
        var delete = await client.DeleteAsync($"/api/documents/{documentId}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var after = await client.GetFromJsonAsync<JsonElement>($"/api/audit?documentId={documentId}");
        Assert.Equal(0, after.GetProperty("total").GetInt32());
        var all = await client.GetFromJsonAsync<JsonElement>("/api/audit?take=200");
        Assert.DoesNotContain(audit.GetProperty("items")[0].GetProperty("id").GetGuid(),
            all.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task ConversationSources_ForgetDeletedDocuments()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var tag = UniqueTag();
        var (documentId, _) = await UploadReadyAsync(client, tag);

        _fixture.Chat.Answer = _ => "The code word is given in the notes [1].";
        var created = await client.PostAsync("/api/conversations", null);
        var conversationId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var ask = await client.PostAsJsonAsync($"/api/conversations/{conversationId}/ask", new { question = "What is the code word?", tags = new[] { tag } });
        Assert.Equal(HttpStatusCode.OK, ask.StatusCode);
        var answer = await ask.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Single(answer.GetProperty("answer").GetProperty("sources").EnumerateArray());

        var audits = await client.GetFromJsonAsync<JsonElement>($"/api/audit?documentId={documentId}");
        Assert.Equal(conversationId, audits.GetProperty("items")[0].GetProperty("conversationId").GetGuid());

        var delete = await client.DeleteAsync($"/api/documents/{documentId}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var conversation = await client.GetFromJsonAsync<JsonElement>($"/api/conversations/{conversationId}");
        var storedAnswer = conversation.GetProperty("messages").EnumerateArray().Last();
        Assert.Empty(storedAnswer.GetProperty("sources").EnumerateArray());
        Assert.DoesNotContain(tag, conversation.GetRawText());
    }

    [Fact]
    public async Task StorageCheck_FindsOrphansAndMissingFiles_AndAdminDeletesOrphans()
    {
        if (!_fixture.Available)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var orphanName = Guid.NewGuid().ToString("N") + ".txt";
        await File.WriteAllTextAsync(Path.Combine(_fixture.StoragePath, orphanName), "orphan");

        var check = await client.GetFromJsonAsync<JsonElement>("/api/system/storage-check");
        Assert.Contains(orphanName, check.GetProperty("orphanFiles").EnumerateArray().Select(e => e.GetString()));

        var delete = await client.PostAsync("/api/admin/storage/orphans/delete", null);
        Assert.Equal(HttpStatusCode.OK, delete.StatusCode);
        Assert.Equal(1, (await delete.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deleted").GetInt32());
        Assert.False(File.Exists(Path.Combine(_fixture.StoragePath, orphanName)));

        // A row whose file is gone is reported (not deleted automatically).
        var tag = UniqueTag();
        var (documentId, _) = await UploadReadyAsync(client, tag);
        var summary = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{documentId}");
        Assert.Equal("Ready", summary.GetProperty("status").GetString());
        var file = Directory.GetFiles(_fixture.StoragePath)
            .SingleOrDefault(f => Path.GetFileNameWithoutExtension(f) == documentId.ToString("N"));
        Assert.NotNull(file);
        File.Delete(file!);

        var after = await client.GetFromJsonAsync<JsonElement>("/api/system/storage-check");
        Assert.Contains(documentId, after.GetProperty("missingFiles").EnumerateArray().Select(e => e.GetProperty("documentId").GetGuid()));
    }

    private static int IndexOf(byte[] haystack, byte[] needle)
    {
        for (var i = 0; i <= haystack.Length - needle.Length; i++)
        {
            if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle))
            {
                return i;
            }
        }

        return -1;
    }
}
