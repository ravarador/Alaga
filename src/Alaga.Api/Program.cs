using Alaga.Api.Status;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddDbContext<AlagaDbContext>(options => options.UseSqlServer(
    builder.Configuration.GetConnectionString(AlagaDbContext.ConnectionName)
    ?? throw new InvalidOperationException($"No connection string named '{AlagaDbContext.ConnectionName}'. Start the app through the AppHost.")));
// Not AddSqlServerDbContext: it pools contexts, and a pooled context can't take a tenant scope.
builder.EnrichSqlServerDbContext<AlagaDbContext>();
// No organisation until sign-in (Milestone 0.2) supplies the signed-in user's: the API sees no tenant data yet.
builder.Services.AddSingleton<ITenantContext>(new FixedTenantContext(TenantScope.None));
// Sign-in will also supply the user the audit log names; until then changes are logged as "Unknown".
builder.Services.AddSingleton<IAuditActor>(FixedAuditActor.Unknown);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddAlagaIdentitySchema();
builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.MapDefaultEndpoints();
app.MapStatusEndpoints();

app.Run();
