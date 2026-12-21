namespace PrivateRag.Infrastructure.Embeddings;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Embeddings;

public static class EmbeddingServiceCollectionExtensions
{
    /// <summary>
    /// Binds <see cref="EmbeddingOptions"/> and, when embedding is enabled, registers the
    /// configured <see cref="IEmbeddingModel"/> with an HTTP client. Invalid settings fail
    /// at startup with a clear message (work item 4.6). When disabled, no model is registered.
    /// </summary>
    public static IServiceCollection AddEmbedding(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(EmbeddingOptions.SectionName).Get<EmbeddingOptions>() ?? new EmbeddingOptions();
        options.Validate();

        services.AddSingleton<IOptions<EmbeddingOptions>>(Options.Create(options));

        if (!options.Enabled)
        {
            return services;
        }

        var clientName = options.IsGemini ? GeminiEmbeddingModel.ProviderName : OllamaEmbeddingModel.ProviderName;
        services.AddHttpClient(clientName, client => client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds));

        services.AddSingleton<IEmbeddingModel>(provider =>
        {
            var httpClient = provider.GetRequiredService<IHttpClientFactory>().CreateClient(clientName);
            return options.IsGemini
                ? new GeminiEmbeddingModel(options, httpClient)
                : new OllamaEmbeddingModel(options, httpClient);
        });

        return services;
    }
}
