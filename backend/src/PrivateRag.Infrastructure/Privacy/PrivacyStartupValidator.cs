namespace PrivateRag.Infrastructure.Privacy;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.Embeddings;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Privacy;

/// <summary>
/// In LocalOnly mode (the default) the host refuses to start when the embedding or answer model is
/// configured to send data off the machine (ADR-0015). A misconfiguration fails loudly instead of
/// silently shipping private documents to a cloud service.
/// </summary>
public sealed class PrivacyStartupValidator : IHostedService
{
    private readonly PrivacyOptions _privacy;
    private readonly EmbeddingOptions _embedding;
    private readonly ChatOptions _chat;

    public PrivacyStartupValidator(IOptions<PrivacyOptions> privacy, IOptions<EmbeddingOptions> embedding, IOptions<ChatOptions> chat)
    {
        _privacy = privacy.Value;
        _embedding = embedding.Value;
        _chat = chat.Value;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _privacy.Validate();
        var problem = PrivacyPolicy.StartupProblem(_privacy.Mode, _embedding, _chat);

        if (problem is not null)
        {
            throw new InvalidOperationException(problem);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
