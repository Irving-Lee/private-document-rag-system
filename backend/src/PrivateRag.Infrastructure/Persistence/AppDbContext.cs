using Microsoft.EntityFrameworkCore;

namespace PrivateRag.Infrastructure.Persistence;

/// <summary>
/// Application database context. Phase 0 intentionally defines no entity sets;
/// document-related entities arrive in a later phase.
/// </summary>
public sealed class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }
}
