namespace PrivateRag.Application.Audit;

/// <summary>One FR-8 audit record as returned by <c>GET /api/audit</c>.</summary>
public sealed record AuditEntryDto(
    Guid Id,
    DateTimeOffset TimestampUtc,
    Guid? ConversationId,
    string Question,
    string FiltersJson,
    IReadOnlyList<Guid> RetrievedChunkIds,
    IReadOnlyList<Guid> DocumentIds,
    string ModelUsed,
    bool WasCloudCall,
    string SearchMode,
    bool Found);

public sealed record AuditPageDto(IReadOnlyList<AuditEntryDto> Items, int Total);

public interface IAuditQueryService
{
    /// <summary>Newest first; <paramref name="documentId"/> keeps records that sent that document's chunks, <paramref name="cloudOnly"/> those sent to a cloud model.</summary>
    Task<AuditPageDto> GetAsync(int skip, int take, Guid? documentId, bool cloudOnly, CancellationToken cancellationToken = default);
}
