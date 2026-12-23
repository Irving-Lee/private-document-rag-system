namespace PrivateRag.Infrastructure.Audit;

using Microsoft.EntityFrameworkCore;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Audit;
using PrivateRag.Domain.Entities;
using PrivateRag.Infrastructure.Persistence;

public sealed class QueryAuditLog : IQueryAuditLog
{
    private readonly AppDbContext _db;

    public QueryAuditLog(AppDbContext db)
    {
        _db = db;
    }

    public async Task WriteAsync(QueryAudit entry, CancellationToken cancellationToken = default)
    {
        _db.QueryAudits.Add(entry);
        await _db.SaveChangesAsync(cancellationToken);
    }
}

public sealed class AuditQueryService : IAuditQueryService
{
    private readonly AppDbContext _db;

    public AuditQueryService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<AuditPageDto> GetAsync(int skip, int take, Guid? documentId, bool cloudOnly, CancellationToken cancellationToken = default)
    {
        var query = _db.QueryAudits.AsNoTracking();

        if (documentId is { } id)
        {
            query = query.Where(audit => audit.Documents.Any(link => link.DocumentId == id));
        }

        if (cloudOnly)
        {
            query = query.Where(audit => audit.WasCloudCall);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .Include(audit => audit.Documents)
            .OrderByDescending(audit => audit.TimestampUtc)
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);

        return new AuditPageDto(rows.Select(ToDto).ToList(), total);
    }

    private static AuditEntryDto ToDto(QueryAudit audit) => new(
        audit.Id,
        audit.TimestampUtc,
        audit.ConversationId,
        audit.Question,
        audit.FiltersJson,
        audit.RetrievedChunkIds,
        audit.Documents.Select(link => link.DocumentId).ToList(),
        audit.ModelUsed,
        audit.WasCloudCall,
        audit.SearchMode,
        audit.Found);
}
