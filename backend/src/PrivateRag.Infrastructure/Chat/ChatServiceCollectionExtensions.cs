namespace PrivateRag.Infrastructure.Chat;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PrivateRag.Application.Chat;
using PrivateRag.Infrastructure.Persistence;

public static class ChatServiceCollectionExtensions
{
    /// <summary>
    /// Binds <see cref="ChatOptions"/> and registers <see cref="AnswerService"/>. When
    /// <c>Chat:Enabled</c> is true, the Ollama model is registered too; otherwise asking for
    /// an answer returns a clear 503 (ADR-0010). Invalid settings fail at startup.
    /// </summary>
    public static IServiceCollection AddChat(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(ChatOptions.SectionName).Get<ChatOptions>() ?? new ChatOptions();
        options.Validate();

        services.AddSingleton(options);
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IAnswerService, AnswerService>();
        services.AddScoped<IConversationStore, PostgresConversationStore>();
        services.AddScoped<IConversationAnswerService, ConversationAnswerService>();

        if (!options.Enabled)
        {
            services.AddScoped<IQueryRewriter, NoOpQueryRewriter>();
            return services;
        }

        services.AddHttpClient(OllamaChatModel.ClientName, client => client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds));
        services.AddSingleton<IChatModel>(provider =>
            new OllamaChatModel(options, provider.GetRequiredService<IHttpClientFactory>().CreateClient(OllamaChatModel.ClientName)));
        services.AddScoped<IQueryRewriter, LlmQueryRewriter>();

        return services;
    }
}

/// <summary>Used when answering is disabled: the conversation service already answers 503.</summary>
internal sealed class NoOpQueryRewriter : IQueryRewriter
{
    public Task<RewriteResult> RewriteAsync(IReadOnlyList<ChatMessage> history, string? previousSearchQuery, string followUp, CancellationToken cancellationToken = default) =>
        Task.FromResult(RewriteResult.AsIs(followUp));
}
