using Childcare.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Childcare.Data;

public class ChildcareDbContext(DbContextOptions<ChildcareDbContext> options) : DbContext(options)
{
    /// <summary>The name of the database resource in the Aspire host and its connection string.</summary>
    public const string ConnectionName = "childcaredb";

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
