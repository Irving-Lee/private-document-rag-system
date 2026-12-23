namespace PrivateRag.IntegrationTests;

using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PrivateRag.Api;
using PrivateRag.Application.Abstractions;
using PrivateRag.Infrastructure.TextExtraction;

/// <summary>
/// ADR-0006: the ingestion worker decrypts a stored file into a temporary plaintext copy. On Unix it must be
/// readable by the user only (0600), because the system temp directory is usually shared with other users.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class TempFilePermissionsTests
{
    private readonly ApiFixture _fixture;

    public TempFilePermissionsTests(ApiFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Decrypted_temp_file_is_readable_by_the_user_only_on_unix()
    {
        if (!_fixture.Available || OperatingSystem.IsWindows())
        {
            return;
        }

        UnixFileMode? seen = null;
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", _fixture.ConnectionString);
            builder.UseSetting("DocumentStorage:BasePath", Path.Combine(Path.GetTempPath(), "privaterag-it-temp-" + Guid.NewGuid().ToString("N")));
            builder.UseSetting("Urls", "http://localhost:0");
            builder.UseSetting("Embedding:Enabled", "false");
            builder.UseSetting("Chat:Enabled", "false");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ITextExtractor>();
                services.AddSingleton<ITextExtractor>(sp => new ModeRecordingExtractor(
                    (ITextExtractor)ActivatorUtilities.CreateInstance(sp, typeof(DocumentTextExtractor)),
                    mode => seen = mode));
            });
        });

        using var client = factory.CreateClient();
        var id = await TestApi.UploadAndWaitReadyAsync(client, "notes.md", "# Private note\n\nThe salary is 4,200 euro.\n");

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, seen);

        var document = await client.GetFromJsonAsync<JsonElement>($"/api/documents/{id}");
        Assert.Equal("Ready", document.GetProperty("status").GetString());
    }

    private sealed class ModeRecordingExtractor(ITextExtractor inner, Action<UnixFileMode> record) : ITextExtractor
    {
        public Task<IReadOnlyList<ExtractedPage>> ExtractAsync(string filePath, string extension, CancellationToken cancellationToken = default)
        {
            if (OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException();
            }

            record(File.GetUnixFileMode(filePath));
            return inner.ExtractAsync(filePath, extension, cancellationToken);
        }
    }
}
