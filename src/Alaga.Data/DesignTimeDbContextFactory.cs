using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Alaga.Data;

/// <summary>
/// Lets `dotnet ef migrations add` build the model without a running database.
/// The connection string is never opened when adding migrations.
/// </summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AlagaDbContext>
{
    public AlagaDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AlagaDbContext>()
            .UseSqlServer("Server=localhost;Database=alagadb;Integrated Security=true;TrustServerCertificate=true")
            .Options;
        return new AlagaDbContext(options);
    }
}
