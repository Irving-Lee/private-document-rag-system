using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.SystemStatus;
using PrivateRag.Infrastructure.Chunking;
using PrivateRag.Infrastructure.Documents;
using PrivateRag.Infrastructure.Persistence;
using PrivateRag.Infrastructure.Storage;
using PrivateRag.Infrastructure.SystemStatus;
using PrivateRag.Infrastructure.TextExtraction;

namespace PrivateRag.Infrastructure;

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
                "Connection string 'DefaultConnection' is not configured.");
        }

        services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));

        services.AddScoped<IDatabaseStatusService, DatabaseStatusService>();

        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddSingleton<ITextExtractor, DocumentTextExtractor>();
        services.AddScoped<IDocumentService, DocumentService>();
        services.AddScoped<IDocumentChunkingService, DocumentChunkingService>();

        return services;
    }
}
