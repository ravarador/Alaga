using Alaga.Data;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>Opens the test platform's SQL Server database with a chosen tenant scope.</summary>
public static class TestDatabase
{
    public static async Task<AlagaDbContext> OpenDatabaseAsync(this AspireAppFixture fixture, TenantScope scope)
    {
        var connectionString = await fixture.App.GetConnectionStringAsync(AlagaDbContext.ConnectionName);
        var services = new ServiceCollection().AddAlagaIdentitySchema().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<AlagaDbContext>()
            .UseApplicationServiceProvider(services)
            .UseSqlServer(connectionString)
            .Options;
        return new AlagaDbContext(options, new FixedTenantContext(scope));
    }
}
