namespace PrivateRag.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pgvector.Npgsql;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Chunks;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.Embeddings;
using PrivateRag.Application.Ingestion;
using PrivateRag.Application.Audit;
using PrivateRag.Application.SystemStatus;
using Microsoft.Extensions.Hosting;
using PrivateRag.Infrastructure.Audit;
using PrivateRag.Infrastructure.Privacy;
using PrivateRag.Infrastructure.Chunking;
using PrivateRag.Infrastructure.Documents;
using PrivateRag.Infrastructure.Embeddings;
using PrivateRag.Infrastructure.Ingestion;
using PrivateRag.Infrastructure.Ocr;
using PrivateRag.Infrastructure.Persistence;
using PrivateRag.Infrastructure.Storage;
using PrivateRag.Infrastructure.SystemStatus;
using PrivateRag.Infrastructure.TextExtraction;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // Bound here (not only in the API) so every host that builds the infrastructure, such as the evaluation runner, uses the configured values.
        services.Configure<DocumentStorageOptions>(configuration.GetSection(DocumentStorageOptions.SectionName));
        services.Configure<ChunkingOptions>(configuration.GetSection(ChunkingOptions.SectionName));
        services.Configure<OcrOptions>(configuration.GetSection(OcrOptions.SectionName));
        services.Configure<PrivacyOptions>(configuration.GetSection(PrivacyOptions.SectionName));
        services.Configure<EncryptionOptions>(configuration.GetSection(EncryptionOptions.SectionName));
        // Fail fast: with encryption enabled (the default) a missing or malformed master key stops the host.
        (configuration.GetSection(EncryptionOptions.SectionName).Get<EncryptionOptions>() ?? new EncryptionOptions()).Validate();
        services.AddHostedService<PrivacyStartupValidator>();

        var connectionString = configuration.GetConnectionString("DefaultConnection");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Connection string 'DefaultConnection' is not configured. Set it with " +
                "'dotnet user-secrets set \"ConnectionStrings:DefaultConnection\" \"...\"' in PrivateRag.Api " +
                "or the environment variable 'ConnectionStrings__DefaultConnection'.");
        }

        // A shared data source with pgvector's vector type registered. The extension's OID is
        // resolved from the database on the first connection, so a missing extension surfaces
        // as a Postgres error (42704) at that point rather than at startup.
        services.AddSingleton(_ =>
        {
            var builder = new NpgsqlDataSourceBuilder(connectionString);
            builder.UseVector();
            return builder.Build();
        });
        services.AddDbContext<AppDbContext>((provider, options) =>
            options.UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>()));

        services.AddSingleton<IFileStorage, LocalFileStorage>();
        // OCR (ADR-0013): local Tesseract command-line tool and PDFium page rendering.
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<IOcrEngine, TesseractOcrEngine>();
        services.AddSingleton<IPdfPageRenderer, PdfiumPageRenderer>();
        services.AddSingleton<ITextExtractor, DocumentTextExtractor>();
        services.AddSingleton<ITextChunker, TextChunker>();
        services.AddSingleton<IIngestionQueue, ChannelIngestionQueue>();

        services.AddScoped<IDatabaseStatusService, DatabaseStatusService>();
        services.AddScoped<IOcrStatusService, OcrStatusService>();
        services.AddScoped<IPrivacyStatusService, PrivacyStatusService>();
        services.AddScoped<IEncryptionStatusService, EncryptionStatusService>();
        services.AddSingleton<IEncryptionRotationService, EncryptionRotationService>();
        services.AddScoped<IStorageCheckService, StorageCheckService>();
        services.AddScoped<IQueryAuditLog, QueryAuditLog>();
        services.AddScoped<IAuditQueryService, AuditQueryService>();
        services.AddScoped<IDocumentProcessor, DocumentProcessor>();
        services.AddScoped<IDocumentService, DocumentService>();
        services.AddScoped<IDocumentChunkQueryService, DocumentChunkQueryService>();
        services.AddSingleton<IChunkEmbeddingStore, ChunkEmbeddingStore>();

        return services;
    }
}
