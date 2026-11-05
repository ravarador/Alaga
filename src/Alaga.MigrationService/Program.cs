using Alaga.Data;
using Alaga.MigrationService;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddSqlServerDbContext<AlagaDbContext>(AlagaDbContext.ConnectionName);
builder.Services.AddAlagaIdentitySchema();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<DatabaseMigrator>();

var host = builder.Build();
host.Run();
