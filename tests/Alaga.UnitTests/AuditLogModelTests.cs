using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Alaga.UnitTests;

/// <summary>Milestone 0.3, task 3: the audit log's model. Builds the model only; no database is opened.</summary>
public class AuditLogModelTests
{
    private static AlagaDbContext CreateContext(IAuditActor? actor = null)
    {
        var services = new ServiceCollection().AddAlagaIdentitySchema().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<AlagaDbContext>()
            .UseApplicationServiceProvider(services)
            .UseSqlServer("Server=localhost;Database=unused")
            .Options;
        return new AlagaDbContext(options, new FixedTenantContext(TenantScope.System), actor);
    }

    [Fact]
    public void AuditLog_IsATenantTable_WithItsTrigger()
    {
        using var db = CreateContext();
        var entity = db.Model.FindEntityType(typeof(AuditEntry))!;

        Assert.Equal("AuditLog", entity.GetTableName());
        Assert.True(typeof(ITenantOwned).IsAssignableFrom(entity.ClrType));
        Assert.NotNull(entity.FindDeclaredQueryFilter(AlagaDbContext.TenantFilter));
        Assert.Contains(entity.GetDeclaredTriggers(), t => t.ModelName == "TR_AuditLog_AppendOnly");
        Assert.Empty(entity.GetForeignKeys());
    }

    [Fact]
    public void ContextWithoutActor_LogsAsUnknown()
    {
        using var db = CreateContext();

        Assert.Equal("Unknown", db.AuditActor.Name);
        Assert.Null(db.AuditActor.UserId);
    }

    [Fact]
    public void Actor_NeedsAName()
    {
        Assert.Throws<ArgumentException>(() => new FixedAuditActor(Guid.NewGuid(), " "));
        Assert.Equal("Alaga system", FixedAuditActor.System.Name);
    }

    [Fact]
    public async Task ChangingAnEntry_IsRefusedBeforeTheDatabase()
    {
        using var db = CreateContext();
        var entry = new AuditEntry
        {
            Id = 1, OrganisationId = Guid.NewGuid(), ActorName = "x", EntityType = "Room", EntityId = "1", Changes = "{}",
        };
        db.AuditLog.Attach(entry);
        entry.ActorName = "y";

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.Contains("append-only", error.Message);
    }
}
