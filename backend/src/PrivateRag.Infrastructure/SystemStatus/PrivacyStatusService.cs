namespace PrivateRag.Infrastructure.SystemStatus;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PrivateRag.Application.Chat;
using PrivateRag.Application.Configuration;
using PrivateRag.Application.Embeddings;
using PrivateRag.Application.Privacy;
using PrivateRag.Application.SystemStatus;
using PrivateRag.Domain.Enums;
using PrivateRag.Infrastructure.Persistence;

public sealed class PrivacyStatusService : IPrivacyStatusService
{
    private readonly AppDbContext _db;
    private readonly PrivacyOptions _privacy;
    private readonly EmbeddingOptions _embedding;
    private readonly ChatOptions _chat;

    public PrivacyStatusService(
        AppDbContext db,
        IOptions<PrivacyOptions> privacy,
        IOptions<EmbeddingOptions> embedding,
        IOptions<ChatOptions> chat)
    {
        _db = db;
        _privacy = privacy.Value;
        _embedding = embedding.Value;
        _chat = chat.Value;
    }

    public async Task<PrivacyStatusDto> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        // Ready documents whose chunks never received vectors: usually a cloud embedding skipped in LocalOnly mode.
        var withoutVectors = await _db.Documents
            .CountAsync(
                d => d.Status == DocumentStatus.Ready && d.ChunkCount > 0 && d.EmbeddedChunkCount == 0,
                cancellationToken);

        var embeddingLocal = PrivacyPolicy.IsLocalEndpoint(_embedding.ResolveEndpoint());
        var chatLocal = PrivacyPolicy.AnswersAreLocal(_chat);
        var problem = PrivacyPolicy.StartupProblem(_privacy.Mode, _embedding, _chat);

        return new PrivacyStatusDto(
            _privacy.Mode.ToString(),
            _privacy.IsLocalOnly,
            _embedding.Provider,
            _embedding.Model,
            _embedding.Enabled,
            embeddingLocal,
            _chat.Model,
            chatLocal,
            _embedding.Enabled && !embeddingLocal,
            withoutVectors,
            problem);
    }
}
