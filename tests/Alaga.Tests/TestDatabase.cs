using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>Opens the test platform's SQL Server database with a chosen tenant scope.</summary>
public static class TestDatabase
{
    public static async Task<AlagaDbContext> OpenDatabaseAsync(
        this AspireAppFixture fixture, TenantScope scope, IAuditActor? actor = null, TimeProvider? time = null) =>
        new(await fixture.DatabaseOptionsAsync(), new FixedTenantContext(scope), actor, time);

    /// <summary>The options the web app's context is built from, for services that open their own contexts.</summary>
    public static async Task<DbContextOptions<AlagaDbContext>> DatabaseOptionsAsync(this AspireAppFixture fixture)
    {
        var connectionString = await fixture.App.GetConnectionStringAsync(AlagaDbContext.ConnectionName);
        var services = new ServiceCollection().AddAlagaIdentitySchema().BuildServiceProvider();
        return new DbContextOptionsBuilder<AlagaDbContext>()
            .UseApplicationServiceProvider(services)
            .UseSqlServer(connectionString)
            .Options;
    }
}
