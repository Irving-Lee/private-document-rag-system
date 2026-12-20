namespace PrivateRag.Infrastructure.Chunking;

using Microsoft.EntityFrameworkCore;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Documents;
using PrivateRag.Infrastructure.Persistence;

public sealed class DocumentChunkQueryService : IDocumentChunkQueryService
{
    private readonly AppDbContext _db;

    public DocumentChunkQueryService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<PagedResultDto<DocumentChunkDto>?> GetChunksAsync(
        Guid documentId,
        int skip,
        int take,
        CancellationToken cancellationToken = default)
    {
        var documentExists = await _db.Documents
            .AsNoTracking()
            .AnyAsync(document => document.Id == documentId, cancellationToken);

        if (!documentExists)
        {
            return null;
        }

        var query = _db.DocumentChunks
            .AsNoTracking()
            .Where(chunk => chunk.DocumentId == documentId);

        var total = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderBy(chunk => chunk.ChunkIndex)
            .Skip(skip)
            .Take(take)
            .Select(chunk => new DocumentChunkDto(
                chunk.Id,
                chunk.DocumentId,
                chunk.ChunkIndex,
                chunk.TextContent,
                chunk.CharacterCount,
                chunk.StartOffset,
                chunk.EndOffset,
                chunk.PageStart,
                chunk.PageEnd,
                chunk.SectionPath,
                chunk.TokenCount,
                chunk.CreatedAt))
            .ToListAsync(cancellationToken);

        return new PagedResultDto<DocumentChunkDto>(items, total);
    }
}
