using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Data;

/// <summary>
/// The Alaga database. Sign-in accounts come from ASP.NET Core Identity (users, logins, tokens
/// and passkeys); roles are not Identity roles but <see cref="RoleAssignment"/> rows, because
/// every role applies to an organisation or a centre.
/// </summary>
public class AlagaDbContext(DbContextOptions<AlagaDbContext> options)
    : IdentityUserContext<
        AlagaUser,
        Guid,
        IdentityUserClaim<Guid>,
        IdentityUserLogin<Guid>,
        IdentityUserToken<Guid>,
        IdentityUserPasskey<Guid>>(options)
{
    /// <summary>The name of the database resource in the Aspire host and its connection string.</summary>
    public const string ConnectionName = "alagadb";

    public DbSet<PlatformStart> PlatformStarts => Set<PlatformStart>();

    public DbSet<Organisation> Organisations => Set<Organisation>();

    public DbSet<Centre> Centres => Set<Centre>();

    public DbSet<RoleAssignment> RoleAssignments => Set<RoleAssignment>();

    public DbSet<Room> Rooms => Set<Room>();

    public DbSet<RulePack> RulePacks => Set<RulePack>();

    public DbSet<RatioRule> RatioRules => Set<RatioRule>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // See IdentitySchema: without it Identity silently builds its oldest tables, with no passkeys.
        if (modelBuilder.Model.FindEntityType(typeof(IdentityUserPasskey<Guid>)) is null)
        {
            throw new InvalidOperationException(
                $"The Identity tables need schema version {IdentitySchema.Version}. " +
                $"Call services.{nameof(IdentitySchema.AddAlagaIdentitySchema)}() in the app that opens {nameof(AlagaDbContext)}.");
        }

        modelBuilder.Entity<PlatformStart>(entity =>
        {
            entity.ToTable("PlatformStarts");
            entity.Property(e => e.BuildVersion).HasMaxLength(200);
            entity.HasIndex(e => e.StartedAtUtc);
        });

        modelBuilder.Entity<AlagaUser>(entity =>
        {
            entity.Property(e => e.DisplayName).HasMaxLength(200);
        });

        modelBuilder.Entity<Organisation>(entity =>
        {
            entity.ToTable("Organisations");
            entity.Property(e => e.Name).HasMaxLength(200);
        });

        modelBuilder.Entity<Centre>(entity =>
        {
            entity.ToTable("Centres");
            entity.Property(e => e.Name).HasMaxLength(200);
            entity.Property(e => e.Province).HasMaxLength(2).IsFixedLength().HasDefaultValue(Provinces.Ontario);
            entity.HasOne(e => e.Organisation)
                .WithMany(o => o.Centres)
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);

            // Lets a role assignment point at "this centre in this organisation" (see below).
            entity.HasAlternateKey(e => new { e.OrganisationId, e.Id });
        });

        modelBuilder.Entity<RoleAssignment>(entity =>
        {
            entity.ToTable("RoleAssignments");
            entity.Property(e => e.Role).HasConversion<string>().HasMaxLength(50);

            entity.HasOne(e => e.User)
                .WithMany(u => u.RoleAssignments)
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Organisation)
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);

            // The centre must belong to the assignment's organisation: the foreign key covers both columns.
            entity.HasOne(e => e.Centre)
                .WithMany()
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // A user holds a given role once per scope: once organisation-wide, and once per centre.
            entity.HasIndex(e => new { e.UserId, e.Role, e.OrganisationId })
                .IsUnique()
                .HasFilter("[CentreId] IS NULL")
                .HasDatabaseName("IX_RoleAssignments_OrganisationWide");
            entity.HasIndex(e => new { e.UserId, e.Role, e.CentreId })
                .IsUnique()
                .HasFilter("[CentreId] IS NOT NULL")
                .HasDatabaseName("IX_RoleAssignments_PerCentre");
        });

        modelBuilder.Entity<Room>(entity =>
        {
            entity.ToTable("Rooms", t => t.HasCheckConstraint(
                "CK_Rooms_LicensedCapacity", "[LicensedCapacity] > 0"));
            entity.Property(e => e.Name).HasMaxLength(200);
            entity.Property(e => e.AgeGroup).HasConversion<string>().HasMaxLength(50);

            entity.HasOne(e => e.Organisation)
                .WithMany()
                .HasForeignKey(e => e.OrganisationId)
                .OnDelete(DeleteBehavior.Restrict);

            // The centre must belong to the room's organisation: the foreign key covers both columns.
            entity.HasOne(e => e.Centre)
                .WithMany(c => c.Rooms)
                .HasForeignKey(e => new { e.OrganisationId, e.CentreId })
                .HasPrincipalKey(c => new { c.OrganisationId, c.Id })
                .OnDelete(DeleteBehavior.Restrict);

            // Two rooms in one centre can't share a name.
            entity.HasIndex(e => new { e.CentreId, e.Name }).IsUnique();
        });

        modelBuilder.Entity<RulePack>(entity =>
        {
            entity.ToTable("RulePacks", t => t.HasCheckConstraint(
                "CK_RulePacks_EffectiveDates", "[EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]"));
            entity.Property(e => e.Province).HasMaxLength(2).IsFixedLength();
            entity.Property(e => e.Name).HasMaxLength(200);
            entity.Property(e => e.Source).HasMaxLength(500);
            entity.HasIndex(e => new { e.Province, e.EffectiveFrom }).IsUnique();
            entity.HasData(OntarioRules.Pack2015);
        });

        modelBuilder.Entity<RatioRule>(entity =>
        {
            entity.ToTable("RatioRules", t =>
            {
                t.HasCheckConstraint("CK_RatioRules_Ratio", "[Staff] > 0 AND [Children] > 0");
                t.HasCheckConstraint("CK_RatioRules_MaxGroupSize", "[MaxGroupSize] > 0");
                t.HasCheckConstraint("CK_RatioRules_Ages", "[MaxAgeMonths] > [MinAgeMonths]");
            });
            entity.Property(e => e.AgeGroup).HasConversion<string>().HasMaxLength(50);
            entity.Ignore(e => e.RatioText);
            entity.HasOne(e => e.RulePack)
                .WithMany(p => p.RatioRules)
                .HasForeignKey(e => e.RulePackId)
                .OnDelete(DeleteBehavior.Cascade);

            // One rule per age group in a pack.
            entity.HasIndex(e => new { e.RulePackId, e.AgeGroup }).IsUnique();
            entity.HasData(OntarioRules.Ratios2015);
        });
    }
}
