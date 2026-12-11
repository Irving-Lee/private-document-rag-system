using Microsoft.EntityFrameworkCore;
using PrivateRag.Application.Abstractions;
using PrivateRag.Application.Chunks;
using PrivateRag.Domain.Entities;
using PrivateRag.Domain.Enums;
using PrivateRag.Infrastructure.Persistence;

namespace PrivateRag.Infrastructure.Chunking;

public sealed class DocumentChunkingService : IDocumentChunkingService
{
    private readonly AppDbContext _dbContext;
    private readonly ChunkingOptions _options;

    public DocumentChunkingService(AppDbContext dbContext)
    {
        _dbContext = dbContext;
        _options = new ChunkingOptions();
        _options.Validate();
    }

    public async Task<IReadOnlyList<DocumentChunkDto>?> GetChunksAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        var documentExists = await _dbContext.Documents
            .AsNoTracking()
            .AnyAsync(document => document.Id == documentId, cancellationToken);

        if (!documentExists)
        {
            return null;
        }

        return await _dbContext.DocumentChunks
            .AsNoTracking()
            .Where(chunk => chunk.DocumentId == documentId)
            .OrderBy(chunk => chunk.ChunkIndex)
            .Select(chunk => new DocumentChunkDto(
                chunk.Id,
                chunk.DocumentId,
                chunk.ChunkIndex,
                chunk.TextContent,
                chunk.CharacterCount,
                chunk.StartCharacterIndex,
                chunk.EndCharacterIndex,
                chunk.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<RebuildDocumentChunksResultDto> RebuildChunksAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        var document = await _dbContext.Documents
            .Include(document => document.Content)
            .FirstOrDefaultAsync(document => document.Id == documentId, cancellationToken);

        if (document is null)
        {
            throw new InvalidOperationException("Document was not found.");
        }

        if (document.Status != DocumentStatus.Processed)
        {
            throw new InvalidOperationException("Only processed documents can be chunked.");
        }

        if (document.Content is null || string.IsNullOrWhiteSpace(document.Content.ExtractedText))
        {
            throw new InvalidOperationException("Only documents with extracted content can be chunked.");
        }

        var existingChunks = await _dbContext.DocumentChunks
            .Where(chunk => chunk.DocumentId == documentId)
            .ToListAsync(cancellationToken);

        if (existingChunks.Count > 0)
        {
            _dbContext.DocumentChunks.RemoveRange(existingChunks);
        }

        var chunks = BuildChunks(documentId, document.Content.ExtractedText);

        if (chunks.Count > 0)
        {
            await _dbContext.DocumentChunks.AddRangeAsync(chunks, cancellationToken);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);

        return new RebuildDocumentChunksResultDto(
            documentId,
            chunks.Count,
            _options.ChunkSize,
            _options.ChunkOverlap);
    }

    private List<DocumentChunk> BuildChunks(Guid documentId, string text)
    {
        var chunks = new List<DocumentChunk>();
        var step = _options.ChunkSize - _options.ChunkOverlap;
        var chunkIndex = 0;
        var start = 0;

        while (start < text.Length)
        {
            var length = Math.Min(_options.ChunkSize, text.Length - start);
            var chunkText = text.Substring(start, length);

            if (!string.IsNullOrWhiteSpace(chunkText))
            {
                var end = start + length - 1;

                chunks.Add(new DocumentChunk(
                    documentId,
                    chunkIndex,
                    chunkText,
                    start,
                    end,
                    DateTimeOffset.UtcNow));

                chunkIndex++;
            }

            if (start + length >= text.Length)
            {
                break;
            }

            start += step;
        }

        return chunks;
    }
}
