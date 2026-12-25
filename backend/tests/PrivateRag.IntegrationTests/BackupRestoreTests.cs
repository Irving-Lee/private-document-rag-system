namespace PrivateRag.IntegrationTests;

using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PrivateRag.Api;

/// <summary>
/// Vault §11 "Backups: ... restore tested periodically": a custom-format pg_dump of the live
/// database is restored into a fresh database in the same container; the API then runs against the
/// restored copy and finds the same document, its chunks and its vectors.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class BackupRestoreTests
{
    private readonly ApiFixture _fixture;

    public BackupRestoreTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task A_database_dump_restores_documents_chunks_and_vectors()
    {
        if (!_fixture.Available)
        {
            return;
        }

        // pg_dump/pg_restore run inside the Testcontainers PostgreSQL. With an external database
        // (PRIVATERAG_TEST_CONNECTION fallback) there is no container to exec into; skip.
        var container = _fixture.Postgres;
        if (container is null)
        {
            return;
        }

        using var client = _fixture.CreateClient();
        var word = "restorable" + Guid.NewGuid().ToString("N")[..8];
        var id = await TestApi.UploadAndWaitReadyAsync(client, $"backup-{Guid.NewGuid():N}.md", $"# Backup check\n\nThe vault keeps the {word} list.\n");

        var builder = new NpgsqlConnectionStringBuilder(_fixture.ConnectionString);
        var password = builder.Password ?? "postgres";
        var restoreDb = "restore_" + Guid.NewGuid().ToString("N")[..10];
        var dumpPath = $"/tmp/vault-{restoreDb}.dump";

        // 1. Backup: compressed custom-format dump of the whole database.
        var dump = await container.ExecAsync(["sh", "-c", $"PGPASSWORD='{password}' pg_dump -U {builder.Username} -d {builder.Database} -Fc -f {dumpPath} && ls -l {dumpPath}"]);
        Assert.True(dump.ExitCode == 0, $"pg_dump failed: {dump.Stderr}");
        Assert.Contains(".dump", dump.Stdout);

        // 2. Restore into a fresh, empty database (the real procedure from docs/backup-restore.md).
        var restore = await container.ExecAsync(["sh", "-c",
            $"PGPASSWORD='{password}' createdb -U {builder.Username} {restoreDb} && PGPASSWORD='{password}' pg_restore -U {builder.Username} -d {restoreDb} --no-owner --no-privileges {dumpPath} && rm -f {dumpPath}"]);
        Assert.True(restore.ExitCode == 0, $"pg_restore failed: {restore.Stderr}");

        // 3. The restored data matches: document, pages, chunks, full-text vectors and embeddings.
        var restoredConnection = new NpgsqlConnectionStringBuilder(builder.ConnectionString) { Database = restoreDb }.ConnectionString;
        await using (var connection = new NpgsqlConnection(restoredConnection))
        {
            await connection.OpenAsync();
            Assert.Equal("Ready", await ScalarAsync(connection, "SELECT status FROM documents WHERE id = @id", id));
            Assert.True(Convert.ToInt64(await ScalarAsync(connection, "SELECT count(*) FROM document_chunks WHERE document_id = @id", id), System.Globalization.CultureInfo.InvariantCulture) > 0);
            Assert.True(Convert.ToInt64(await ScalarAsync(connection,
                "SELECT count(*) FROM chunk_embeddings e JOIN document_chunks c ON c.id = e.chunk_id WHERE c.document_id = @id", id), System.Globalization.CultureInfo.InvariantCulture) > 0);

            // Vector values survive byte for byte.
            var originalVector = await ScalarAsync(connection,
                "SELECT e.embedding::text FROM chunk_embeddings e JOIN document_chunks c ON c.id = e.chunk_id WHERE c.document_id = @id ORDER BY c.chunk_index LIMIT 1", id);
            await using (var original = new NpgsqlConnection(_fixture.ConnectionString))
            {
                await original.OpenAsync();
                var liveVector = await ScalarAsync(original,
                    "SELECT e.embedding::text FROM chunk_embeddings e JOIN document_chunks c ON c.id = e.chunk_id WHERE c.document_id = @id ORDER BY c.chunk_index LIMIT 1", id);
                Assert.Equal(liveVector, originalVector);
            }
        }

        // 4. The API runs against the restored copy: the document is there and the text is searchable.
        await using var api = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("ConnectionStrings:DefaultConnection", restoredConnection);
            host.UseSetting("DocumentStorage:BasePath", _fixture.StoragePath);
            host.UseSetting("Urls", "http://localhost:0");
            host.UseSetting("Encryption:MasterKey", ApiFixture.TestKey);
            host.UseSetting("Embedding:Enabled", "false");
            host.UseSetting("Chat:Enabled", "false");
            host.ConfigureServices(services => services.AddSingleton<IStartupFilter, LoopbackRemoteIpFilter>());
        });

        using var restoredClient = api.CreateClient();
        var document = await restoredClient.GetFromJsonAsync<JsonElement>($"/api/documents/{id}");
        Assert.Equal("Ready", document.GetProperty("status").GetString());

        var search = await restoredClient.PostAsJsonAsync("/api/search", new { query = word }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        search.EnsureSuccessStatusCode();
        Assert.Contains(id.ToString(), (await search.Content.ReadFromJsonAsync<JsonElement>()).GetRawText());

        // 5. The stored original is still there and decrypts through the API.
        var content = await restoredClient.GetFromJsonAsync<JsonElement>($"/api/documents/{id}/content");
        Assert.Contains(word, content.GetProperty("pages")[0].GetProperty("text").GetString());
    }

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql, Guid id)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", id);
        var value = await command.ExecuteScalarAsync();
        return value is DBNull ? null : value;
    }
}
