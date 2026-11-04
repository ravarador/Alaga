using Alaga.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Data;

public class AlagaDbContext(DbContextOptions<AlagaDbContext> options) : DbContext(options)
{
    /// <summary>The name of the database resource in the Aspire host and its connection string.</summary>
    public const string ConnectionName = "alagadb";

    public DbSet<PlatformStart> PlatformStarts => Set<PlatformStart>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PlatformStart>(entity =>
        {
            entity.ToTable("PlatformStarts");
            entity.Property(e => e.BuildVersion).HasMaxLength(200);
            entity.HasIndex(e => e.StartedAtUtc);
        });
    }
}
