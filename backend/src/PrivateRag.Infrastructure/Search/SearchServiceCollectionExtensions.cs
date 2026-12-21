namespace PrivateRag.Infrastructure.Search;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PrivateRag.Application.Embeddings;
using PrivateRag.Application.Search;

public static class SearchServiceCollectionExtensions
{
    /// <summary>
    /// Binds <see cref="SearchOptions"/> (invalid values fail at startup) and registers hybrid
    /// search. Call after <c>AddEmbedding</c>: <see cref="QueryEmbedder"/> uses its
    /// <see cref="EmbeddingOptions"/>; the embedding model itself is optional (keyword-only fallback).
    /// </summary>
    public static IServiceCollection AddSearch(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(SearchOptions.SectionName).Get<SearchOptions>() ?? new SearchOptions();
        options.Validate();

        services.AddSingleton(options);
        services.AddSingleton<ISearchCandidateSource, PostgresSearchCandidateSource>();
        services.AddSingleton<IQueryEmbedder, QueryEmbedder>();
        services.AddScoped<ISearchService, SearchService>();

        return services;
    }
}
