using Alaga.Data;
using Alaga.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 0.2, task 1: the database model for accounts, organisations, centres and roles.
/// Builds the model only; no database is opened.
/// </summary>
public class AccountsModelTests
{
    private static AlagaDbContext CreateContext() => new DesignTimeDbContextFactory().CreateDbContext([]);

    [Theory]
    [InlineData(typeof(AlagaUser), "AspNetUsers")]
    [InlineData(typeof(IdentityUserPasskey<Guid>), "AspNetUserPasskeys")]
    [InlineData(typeof(IdentityUserLogin<Guid>), "AspNetUserLogins")]
    [InlineData(typeof(IdentityUserToken<Guid>), "AspNetUserTokens")]
    [InlineData(typeof(Organisation), "Organisations")]
    [InlineData(typeof(Centre), "Centres")]
    [InlineData(typeof(RoleAssignment), "RoleAssignments")]
    public void Model_HasTable(Type entity, string table)
    {
        using var db = CreateContext();

        var entityType = db.Model.FindEntityType(entity);

        Assert.NotNull(entityType);
        Assert.Equal(table, entityType.GetTableName());
    }

    [Fact]
    public void RoleAssignment_StoresRoleByName()
    {
        using var db = CreateContext();

        var role = db.Model.FindEntityType(typeof(RoleAssignment))!.FindProperty(nameof(RoleAssignment.Role))!;

        Assert.Equal(typeof(string), role.GetProviderClrType());
    }

    [Fact]
    public void RoleAssignment_CentreMustBelongToItsOrganisation()
    {
        using var db = CreateContext();

        var toCentre = db.Model.FindEntityType(typeof(RoleAssignment))!
            .GetForeignKeys()
            .Single(fk => fk.PrincipalEntityType.ClrType == typeof(Centre));

        Assert.Equal(
            [nameof(RoleAssignment.OrganisationId), nameof(RoleAssignment.CentreId)],
            toCentre.Properties.Select(p => p.Name));
        Assert.Equal(
            [nameof(Centre.OrganisationId), nameof(Centre.Id)],
            toCentre.PrincipalKey.Properties.Select(p => p.Name));
    }

    [Fact]
    public void Model_HasNoPendingChanges()
    {
        using var db = CreateContext();

        Assert.False(db.Database.HasPendingModelChanges(), "Run `dotnet ef migrations add` for the model changes.");
    }

    [Fact]
    public void Context_WithoutIdentitySchema_RefusesToBuildModel()
    {
        // A fresh EF service provider, so the model isn't served from the cache of an earlier test.
        var options = new DbContextOptionsBuilder<AlagaDbContext>()
            .UseApplicationServiceProvider(new ServiceCollection().BuildServiceProvider())
            .UseSqlServer("Server=localhost;Database=unused")
            .EnableServiceProviderCaching(false)
            .Options;
        using var db = new AlagaDbContext(options);

        var error = Assert.Throws<InvalidOperationException>(() => db.Model);
        Assert.Contains(nameof(IdentitySchema.AddAlagaIdentitySchema), error.Message);
    }
}
