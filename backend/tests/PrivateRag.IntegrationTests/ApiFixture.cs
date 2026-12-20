namespace PrivateRag.IntegrationTests;

using System.Diagnostics;
using Microsoft.AspNetCore.Mvc.Testing;
using PrivateRag.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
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

        // pgvector/pgvector:pg16 has no alpine variant.
        _postgres = new PostgreSqlBuilder("pgvector/pgvector:pg16")
            .Build();

        await _postgres.StartAsync();
        await StartApiAsync(_postgres.GetConnectionString(), truncateExisting: false);
        Available = true;
    }

    private async Task StartApiAsync(string connectionString, bool truncateExisting)
    {
        // The vector type must exist before the API's data source opens its first connection
        // (Npgsql reads the database's types once per data source, and pgvector's resolver is
        // fixed then). Create it on a plain connection before the host starts, because the
        // ingestion worker queries the database as soon as it starts. A non-superuser database
        // user may lack permission; the migration then reports the missing extension.
        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync();
            try
            {
                await using var command = new NpgsqlCommand("CREATE EXTENSION IF NOT EXISTS vector;", connection);
                await command.ExecuteNonQueryAsync();
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
            {
            }
        }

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
