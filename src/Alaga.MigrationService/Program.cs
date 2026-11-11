using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Alaga.MigrationService;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddDbContext<AlagaDbContext>(options => options.UseSqlServer(
    builder.Configuration.GetConnectionString(AlagaDbContext.ConnectionName)
    ?? throw new InvalidOperationException($"No connection string named '{AlagaDbContext.ConnectionName}'. Start the app through the AppHost.")));
// Not AddSqlServerDbContext: it pools contexts, and a pooled context can't take a tenant scope.
builder.EnrichSqlServerDbContext<AlagaDbContext>();
// The migration service works across every organisation.
builder.Services.AddSingleton<ITenantContext>(new FixedTenantContext(TenantScope.System));
builder.Services.AddSingleton<IAuditActor>(FixedAuditActor.System);
builder.Services.AddAlagaIdentitySchema();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<DatabaseMigrator>();

var host = builder.Build();
host.Run();
