namespace PrivateRag.Application.Chat;

using System.Text.Json;
using PrivateRag.Application.Privacy;
using PrivateRag.Application.Search;
using PrivateRag.Domain.Entities;

/// <summary>Builds the FR-8 audit record for one answer from the context that was sent to the model.</summary>
internal static class AuditEntryFactory
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static QueryAudit Create(
        Guid? conversationId,
        string question,
        SearchRequest request,
        IReadOnlyList<PromptSource> sources,
        string searchMode,
        IChatModel model,
        ChatOptions options,
        bool found,
        DateTimeOffset now) =>
        new(
            Guid.NewGuid(),
            now,
            conversationId,
            question,
            JsonSerializer.Serialize(new
            {
                docTypes = request.DocTypes,
                tags = request.Tags,
                documentDateFrom = request.DocumentDateFrom,
                documentDateTo = request.DocumentDateTo,
            }, Json),
            sources.Select(s => s.Result.ChunkId).ToList(),
            sources.Select(s => s.Result.DocumentId).ToList(),
            model.ModelId,
            !PrivacyPolicy.AnswersAreLocal(options),
            searchMode,
            found);
}
