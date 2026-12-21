namespace PrivateRag.Infrastructure.Chunking;

using Microsoft.EntityFrameworkCore;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Documents;
using PrivateRag.Application.Embeddings;
using PrivateRag.Infrastructure.Persistence;

public sealed class DocumentChunkQueryService : IDocumentChunkQueryService
{
    private readonly AppDbContext _db;
    private readonly IChunkEmbeddingStore _embeddingStore;

    public DocumentChunkQueryService(AppDbContext db, IChunkEmbeddingStore embeddingStore)
    {
        _db = db;
        _embeddingStore = embeddingStore;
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

        var chunks = await query
            .OrderBy(chunk => chunk.ChunkIndex)
            .Skip(skip)
            .Take(take)
            .Select(chunk => new
            {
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
                chunk.CreatedAt,
                chunk.ContextHeader
            })
            .ToListAsync(cancellationToken);

        // chunk_embeddings is outside the EF model, so "embedded with" is a second lookup.
        var embeddings = await _embeddingStore.GetByChunkIdsAsync(
            chunks.Select(chunk => chunk.Id).ToList(),
            cancellationToken);
        var modelsByChunk = embeddings
            .GroupBy(embedding => embedding.ChunkId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<string>)group.Select(e => e.ModelId).Order().ToList());

        var items = chunks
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
                chunk.CreatedAt,
                chunk.ContextHeader,
                modelsByChunk.TryGetValue(chunk.Id, out var models) ? models : []))
            .ToList();

        return new PagedResultDto<DocumentChunkDto>(items, total);
    }
}
