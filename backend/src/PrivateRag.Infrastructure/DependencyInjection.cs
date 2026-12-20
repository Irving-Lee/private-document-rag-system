namespace PrivateRag.Infrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Chunks;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.Ingestion;
using PrivateRag.Application.SystemStatus;
using PrivateRag.Infrastructure.Chunking;
using PrivateRag.Infrastructure.Documents;
using PrivateRag.Infrastructure.Ingestion;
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
        var connectionString = configuration.GetConnectionString("DefaultConnection");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Connection string 'DefaultConnection' is not configured. Set it with " +
                "'dotnet user-secrets set \"ConnectionStrings:DefaultConnection\" \"...\"' in PrivateRag.Api " +
                "or the environment variable 'ConnectionStrings__DefaultConnection'.");
        }

        services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));


        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddSingleton<ITextExtractor, DocumentTextExtractor>();
        services.AddSingleton<ITextChunker, TextChunker>();
        services.AddSingleton<IIngestionQueue, ChannelIngestionQueue>();

        services.AddScoped<IDatabaseStatusService, DatabaseStatusService>();
        services.AddScoped<IDocumentProcessor, DocumentProcessor>();
        services.AddScoped<IDocumentService, DocumentService>();
        services.AddScoped<IDocumentChunkQueryService, DocumentChunkQueryService>();

        return services;
    }
}
