namespace PrivateRag.Infrastructure.Embeddings;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.Embeddings;

public static class EmbeddingServiceCollectionExtensions
{
    /// <summary>
    /// Binds <see cref="EmbeddingOptions"/> and, when embedding is enabled, registers the
    /// configured <see cref="IEmbeddingModel"/> with an HTTP client and the
    /// <see cref="ChunkEmbeddingPipeline"/> the ingestion worker uses. Invalid settings fail
    /// at startup with a clear message (work item 4.6). When disabled, no model is registered,
    /// so <c>DocumentProcessor</c> finishes at <c>Ready</c> without vectors.
    /// </summary>
    public static IServiceCollection AddEmbedding(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(EmbeddingOptions.SectionName).Get<EmbeddingOptions>() ?? new EmbeddingOptions();
        options.Validate();

        services.AddSingleton<IOptions<EmbeddingOptions>>(Options.Create(options));
        services.AddScoped<IEmbeddingStatusService, EmbeddingStatusService>();
        services.AddScoped<IEmbeddingReembedService, EmbeddingReembedService>();

        if (!options.Enabled)
        {
            return services;
        }

        var privacy = configuration.GetSection(PrivacyOptions.SectionName).Get<PrivacyOptions>() ?? new PrivacyOptions();
        var clientName = options.IsGemini ? GeminiEmbeddingModel.ProviderName : OllamaEmbeddingModel.ProviderName;
        services.AddHttpClient(clientName, client => client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds));

        services.AddSingleton<IEmbeddingModel>(provider =>
        {
            var httpClient = provider.GetRequiredService<IHttpClientFactory>().CreateClient(clientName);
            return options.IsGemini
                ? new GeminiEmbeddingModel(options, httpClient, Options.Create(privacy))
                : new OllamaEmbeddingModel(options, httpClient);
        });

        services.AddScoped<IEmbeddingModelRegistry, EmbeddingModelRegistry>();
        services.AddScoped<ChunkEmbeddingPipeline>();

        return services;
    }
}
