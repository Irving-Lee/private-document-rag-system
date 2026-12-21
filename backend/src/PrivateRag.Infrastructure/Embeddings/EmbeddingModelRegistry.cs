namespace PrivateRag.Infrastructure.Embeddings;

using Microsoft.EntityFrameworkCore;
using PrivateRag.Application.Embeddings;
using PrivateRag.Domain.Entities;
using PrivateRag.Infrastructure.Persistence;

/// <summary>
/// Upserts <c>embedding_models</c> through EF Core. The row is written once per model id;
/// a second process using the same id with another provider or size would make stored
/// vectors ambiguous, so that is rejected instead of silently overwritten.
/// </summary>
public sealed class EmbeddingModelRegistry : IEmbeddingModelRegistry
{
    private readonly AppDbContext _db;

    public EmbeddingModelRegistry(AppDbContext db)
    {
        _db = db;
    }

    public async Task EnsureRegisteredAsync(IEmbeddingModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);

        var existing = await _db.EmbeddingModels
            .AsNoTracking()
            .FirstOrDefaultAsync(row => row.ModelId == model.ModelId, cancellationToken);

        if (existing is not null)
        {
            if (existing.Provider != model.Provider ||
                existing.Dimensions != model.Dimensions ||
                existing.Normalization != model.Normalization)
            {
                throw new InvalidOperationException(
                    $"Embedding model '{model.ModelId}' is already recorded as {existing.Provider} / " +
                    $"{existing.Dimensions}-d / {existing.Normalization}, but the configuration now says " +
                    $"{model.Provider} / {model.Dimensions}-d / {model.Normalization}. Use a different " +
                    "Embedding:Model name or remove the old vectors.");
            }

            return;
        }

        _db.EmbeddingModels.Add(new EmbeddingModel(model.ModelId, model.Provider, model.Dimensions, model.Normalization, DateTimeOffset.UtcNow));
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Another worker inserted the same row concurrently; the next run sees it.
            _db.Entry(_db.EmbeddingModels.Local.Single(entry => entry.ModelId == model.ModelId)).State = EntityState.Detached;
        }
    }
}
