namespace PrivateRag.IntegrationTests;

using System.Diagnostics;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using System.Net;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PrivateRag.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Embeddings;
using PrivateRag.Infrastructure.Persistence;
using PrivateRag.TestSupport;
using Testcontainers.PostgreSql;

/// <summary>
/// Starts PostgreSQL in a container, runs the migrations and hosts the API
/// in-process with a temporary storage directory. When Docker is not
/// available the fixture reports <see cref="Available"/> = false and the
/// tests return early (CI always has Docker).
/// Embedding is enabled with <see cref="Embedding"/> (a deterministic fake), so the
/// end-to-end tests run the real Chunking -> Embedding -> Ready pipeline. Tests that
/// need embedding disabled use <see cref="CreateApiWithoutEmbedding"/>.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _postgres;
    private WebApplicationFactory<Program>? _factory;

    public bool Available { get; private set; }

    public FakeEmbeddingModel Embedding { get; } = new();

    /// <summary>The answer model of the main host (Chat:Enabled=true); set <c>Answer</c> per test.</summary>
    public FakeChatModel Chat { get; } = new();

    public string? ConnectionString { get; private set; }

    /// <summary>The Testcontainers database, or null when the external-connection fallback is used.</summary>
    public PostgreSqlContainer? Postgres => _postgres;

    /// <summary>Test-only master key for stored-file encryption (ADR-0006).</summary>
    public const string TestKey = "dmF1bHQtY2ktdGVzdC1rZXktMDAwMDAwMDAwMDAwMDA=";

    public string StoragePath { get; } = Path.Combine(Path.GetTempPath(), "privaterag-it-" + Guid.NewGuid().ToString("N"));

    public HttpClient CreateClient() =>
        (_factory ?? throw new InvalidOperationException("Fixture not initialized.")).CreateClient();

    public IServiceScope CreateScope() =>
        (_factory ?? throw new InvalidOperationException("Fixture not initialized.")).Services.CreateScope();

    /// <summary>An API host on the same database with Embedding:Enabled=false (default). Dispose it after use.</summary>
    public WebApplicationFactory<Program> CreateApiWithoutEmbedding() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
            builder.UseSetting("DocumentStorage:BasePath", Path.Combine(Path.GetTempPath(), "privaterag-it-noembed-" + Guid.NewGuid().ToString("N")));
            builder.UseSetting("Urls", "http://localhost:0");
            builder.UseSetting("Encryption:MasterKey", TestKey);
            builder.UseSetting("Embedding:Enabled", "false");
            builder.UseSetting("Chat:Enabled", "false");
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, LoopbackRemoteIpFilter>());
        });

    /// <summary>
    /// An API host on the same database with a small per-document chunk cap (ADR-0018). Dispose it after use.
    /// </summary>
    public WebApplicationFactory<Program> CreateApiWithChunkCap(int maxChunksPerDocument) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
            builder.UseSetting("DocumentStorage:BasePath", Path.Combine(Path.GetTempPath(), "privaterag-it-cap-" + Guid.NewGuid().ToString("N")));
            builder.UseSetting("Urls", "http://localhost:0");
            builder.UseSetting("Encryption:MasterKey", TestKey);
            builder.UseSetting("Embedding:Enabled", "false");
            builder.UseSetting("Chat:Enabled", "false");
            builder.UseSetting("Chunking:MaxChunksPerDocument", maxChunksPerDocument.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, LoopbackRemoteIpFilter>());
        });

    /// <summary>
    /// An API host on the same database configured for a cloud embedding provider with
    /// <c>Privacy:Mode=AllowCloud</c>; the fake model stands in for Gemini. Its own in-process
    /// ingestion queue processes uploads sent through it. Dispose it after use.
    /// </summary>
    public WebApplicationFactory<Program> CreateApiWithCloudEmbedding() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
            builder.UseSetting("DocumentStorage:BasePath", Path.Combine(Path.GetTempPath(), "privaterag-it-cloud-" + Guid.NewGuid().ToString("N")));
            builder.UseSetting("Urls", "http://localhost:0");
            builder.UseSetting("Encryption:MasterKey", TestKey);
            builder.UseSetting("Privacy:Mode", "AllowCloud");
            builder.UseSetting("Embedding:Enabled", "true");
            builder.UseSetting("Embedding:Provider", "gemini");
            builder.UseSetting("Embedding:Model", "gemini-embedding-001");
            builder.UseSetting("Embedding:ApiKey", "test-key");
            builder.UseSetting("Embedding:Endpoint", "https://generativelanguage.googleapis.com");
            builder.UseSetting("Chat:Enabled", "false");
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, LoopbackRemoteIpFilter>());
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmbeddingModel>();
                services.AddSingleton<IEmbeddingModel>(Embedding);
                services.RemoveAll<IChatModel>();
            });
        });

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
            builder.UseSetting("Encryption:MasterKey", TestKey);
            builder.UseSetting("Embedding:Enabled", "true");
            builder.UseSetting("Embedding:Provider", "ollama");
            builder.UseSetting("Embedding:Model", Embedding.ModelId);
            builder.UseSetting("Chat:Enabled", "true");
            builder.UseSetting("Chat:Model", Chat.ModelId);
            // Phase 12: the deterministic fake embeddings give low cosine similarities, so the evidence
            // threshold (ADR-0016) is off here; it has its own unit tests and golden-set item.
            builder.UseSetting("Chat:MinEvidenceSimilarity", "0");
            // TestServer has no socket, so the admin loopback check needs a remote address.
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, LoopbackRemoteIpFilter>());
            builder.ConfigureTestServices(services =>
            {
                // No Ollama in CI: the pipeline talks to the deterministic fake instead.
                services.RemoveAll<IEmbeddingModel>();
                services.AddSingleton<IEmbeddingModel>(Embedding);
                services.RemoveAll<IChatModel>();
                services.AddSingleton<IChatModel>(Chat);
            });
        });

        ConnectionString = connectionString;

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();

        if (truncateExisting)
        {
            await db.Database.ExecuteSqlRawAsync("TRUNCATE TABLE documents, query_audit CASCADE;");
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

/// <summary>TestServer reports no remote address; pretend every in-process request comes from localhost.</summary>
internal sealed class LoopbackRemoteIpFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Loopback;
            return nextMiddleware();
        });
        next(app);
    };
}
