using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace Alaga.Data;

/// <summary>
/// Lets `dotnet ef migrations add` build the model without a running database.
/// The connection string is never opened when adding migrations.
/// </summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AlagaDbContext>
{
    public AlagaDbContext CreateDbContext(string[] args)
    {
        // Identity takes its table version from the app's services (see IdentitySchema).
        var services = new ServiceCollection().AddAlagaIdentitySchema().BuildServiceProvider();

        var options = new DbContextOptionsBuilder<AlagaDbContext>()
            .UseApplicationServiceProvider(services)
            .UseSqlServer("Server=localhost;Database=alagadb;Integrated Security=true;TrustServerCertificate=true")
            .Options;
        // System scope, so `dotnet ef database update` can run migrations that touch tenant rows.
        return new AlagaDbContext(options, new FixedTenantContext(TenantScope.System));
    }
}
