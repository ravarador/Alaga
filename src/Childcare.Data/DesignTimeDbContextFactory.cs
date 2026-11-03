using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Childcare.Data;

/// <summary>
/// Lets `dotnet ef migrations add` build the model without a running database.
/// The connection string is never opened when adding migrations.
/// </summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ChildcareDbContext>
{
    public ChildcareDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ChildcareDbContext>()
            .UseSqlServer("Server=localhost;Database=childcaredb;Integrated Security=true;TrustServerCertificate=true")
            .Options;
        return new ChildcareDbContext(options);
    }
}
