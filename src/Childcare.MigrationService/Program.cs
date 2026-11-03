using Childcare.Data;
using Childcare.MigrationService;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.AddSqlServerDbContext<ChildcareDbContext>(ChildcareDbContext.ConnectionName);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<DatabaseMigrator>();

var host = builder.Build();
host.Run();
