namespace PrivateRag.IntegrationTests;

using System.Diagnostics;
using Microsoft.AspNetCore.Mvc.Testing;
using PrivateRag.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PrivateRag.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

/// <summary>
/// Starts PostgreSQL in a container, runs the migrations and hosts the API
/// in-process with a temporary storage directory. When Docker is not
/// available the fixture reports <see cref="Available"/> = false and the
/// tests return early (CI always has Docker).
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _postgres;
    private WebApplicationFactory<Program>? _factory;

    public bool Available { get; private set; }

    public string StoragePath { get; } = Path.Combine(Path.GetTempPath(), "privaterag-it-" + Guid.NewGuid().ToString("N"));

    public HttpClient CreateClient() =>
        (_factory ?? throw new InvalidOperationException("Fixture not initialized.")).CreateClient();

    public IServiceScope CreateScope() =>
        (_factory ?? throw new InvalidOperationException("Fixture not initialized.")).Services.CreateScope();

    public async Task InitializeAsync()
    {
        // Local fallback when Docker cannot run (e.g. restricted kernels):
        // point the tests at an existing PostgreSQL database instead.
        var externalConnection = Environment.GetEnvironmentVariable("PRIVATERAG_TEST_CONNECTION");

        if (!string.IsNullOrWhiteSpace(externalConnection))
        {
            await StartApiAsync(externalConnection, truncateExisting: true);
            Available = true;
            return;
        }

        if (!await DockerIsAvailableAsync())
        {
            Available = false;
            return;
        }

        _postgres = new PostgreSqlBuilder("postgres:16-alpine")
            .Build();

        await _postgres.StartAsync();
        await StartApiAsync(_postgres.GetConnectionString(), truncateExisting: false);
        Available = true;
    }

    private async Task StartApiAsync(string connectionString, bool truncateExisting)
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
            builder.UseSetting("DocumentStorage:BasePath", StoragePath);
            builder.UseSetting("Urls", "http://localhost:0");
        });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();

        if (truncateExisting)
        {
            await db.Database.ExecuteSqlRawAsync("TRUNCATE TABLE documents CASCADE;");
        }
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
        }

        if (Directory.Exists(StoragePath))
        {
            Directory.Delete(StoragePath, recursive: true);
        }
    }

    private static async Task<bool> DockerIsAvailableAsync()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("docker", "info")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            });

            if (process is null)
            {
                return false;
            }

            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
