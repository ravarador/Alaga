using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 0.3, task 2: the tenant scope, the query filters and the save check. Builds the
/// model only; the save check refuses before any database is opened.
/// </summary>
public class TenantIsolationModelTests
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();

    private static AlagaDbContext CreateContext(TenantScope? scope)
    {
        var services = new ServiceCollection().AddAlagaIdentitySchema().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<AlagaDbContext>()
            .UseApplicationServiceProvider(services)
            .UseSqlServer("Server=localhost;Database=unused")
            .Options;
        return scope is null ? new AlagaDbContext(options) : new AlagaDbContext(options, new FixedTenantContext(scope));
    }

    private static Room RoomIn(Guid organisationId) => new()
    {
        Id = Guid.NewGuid(), OrganisationId = organisationId, CentreId = Guid.NewGuid(), Name = "Room",
        AgeGroup = AgeGroup.Toddler, LicensedCapacity = 10,
    };

    [Fact]
    public void Scope_AllowsOnlyWhatItCovers()
    {
        Assert.False(TenantScope.None.Allows(A));
        Assert.True(TenantScope.System.Allows(A));
        Assert.True(TenantScope.ForOrganisation(A).Allows(A));
        Assert.False(TenantScope.ForOrganisation(A).Allows(B));
        Assert.Throws<ArgumentException>(() => TenantScope.ForOrganisation(Guid.Empty));
    }

    [Fact]
    public void ContextWithoutTenantContext_HasNoScope()
    {
        using var db = CreateContext(null);

        Assert.Same(TenantScope.None, db.TenantScope);
    }

    [Fact]
    public void DesignTimeContext_HasSystemScope()
    {
        using var db = new DesignTimeDbContextFactory().CreateDbContext([]);

        Assert.Same(TenantScope.System, db.TenantScope);
    }

    [Fact]
    public void EveryEntityWithAnOrganisation_IsTenantOwned_AndFiltered()
    {
        using var db = CreateContext(TenantScope.System);

        var withOrganisation = db.Model.GetEntityTypes()
            .Where(e => e.FindProperty(nameof(ITenantOwned.OrganisationId)) is not null)
            .ToList();

        Assert.NotEmpty(withOrganisation);
        Assert.All(withOrganisation, e =>
        {
            Assert.True(typeof(ITenantOwned).IsAssignableFrom(e.ClrType), $"{e.ClrType.Name} has an OrganisationId but isn't ITenantOwned.");
            Assert.NotNull(e.FindDeclaredQueryFilter(AlagaDbContext.TenantFilter));
        });
        Assert.NotNull(db.Model.FindEntityType(typeof(Organisation))!.FindDeclaredQueryFilter(AlagaDbContext.TenantFilter));
    }

    [Fact]
    public void RowLevelSecurity_ListsEveryTenantTable()
    {
        using var db = CreateContext(TenantScope.System);

        var tenantTables = db.Model.GetEntityTypes()
            .Where(e => typeof(ITenantOwned).IsAssignableFrom(e.ClrType) || e.ClrType == typeof(Organisation))
            .Select(e => e.GetTableName())
            .Order();

        Assert.Equal(tenantTables, RowLevelSecurity.Tables.Select(t => t.Table).Order());
    }

    [Fact]
    public async Task Saving_AnotherOrganisationsRow_IsRefused()
    {
        using var db = CreateContext(TenantScope.ForOrganisation(A));
        db.Rooms.Add(RoomIn(B));

        var error = await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
        Assert.Contains(B.ToString(), error.Message);
        Assert.Throws<TenantViolationException>(() => db.SaveChanges());
    }

    [Fact]
    public async Task Saving_WithNoScope_IsRefused()
    {
        using var db = CreateContext(TenantScope.None);
        db.Organisations.Add(new Organisation { Id = A, Name = "New" });

        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task MovingARowOutOfScope_IsRefused()
    {
        using var db = CreateContext(TenantScope.ForOrganisation(A));
        var room = RoomIn(A);
        db.Rooms.Attach(room);
        room.OrganisationId = B;

        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task DeletingAnotherOrganisationsRow_IsRefused()
    {
        using var db = CreateContext(TenantScope.ForOrganisation(A));
        var room = RoomIn(B);
        db.Rooms.Attach(room);
        db.Rooms.Remove(room);

        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public void Scope_DescribesItself()
    {
        Assert.Equal("none", TenantScope.None.ToString());
        Assert.Equal("system", TenantScope.System.ToString());
        Assert.Equal($"organisation {A}", TenantScope.ForOrganisation(A).ToString());
    }
}
