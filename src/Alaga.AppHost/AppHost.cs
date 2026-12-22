using Microsoft.Extensions.Configuration;

var builder = DistributedApplication.CreateBuilder(args);

// SQL Server runs in Docker. Its data lives in a Docker volume, so it survives stopping and
// restarting the host. Aspire generates the SQL password once and keeps it in this project's
// user secrets, so the same password keeps working with the saved data.
//
// Settings (appsettings, user secrets, or command-line `--Database:UseDataVolume=false`):
//   Database:UseDataVolume  - keep data between runs (default true). Tests turn it off.
//   Database:DataVolumeName - use a specific volume name instead of the generated one.
var sql = builder.AddSqlServer("sql");

if (builder.Configuration.GetValue("Database:UseDataVolume", defaultValue: true))
{
    sql.WithDataVolume(builder.Configuration["Database:DataVolumeName"]);
}

var db = sql.AddDatabase("alagadb");

// Brings the database schema up to date, records the start, then exits.
var migrations = builder.AddProject<Projects.Alaga_MigrationService>("migrations")
    .WithReference(db)
    .WaitFor(db);

var api = builder.AddProject<Projects.Alaga_Api>("api")
    .WithHttpHealthCheck("/health")
    .WithReference(db)
    .WaitForCompletion(migrations);

// The web app signs people in, so it reads accounts from the database too.
var web = builder.AddProject<Projects.Alaga_Web>("web")
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health")
    .WithReference(api)
    .WithReference(db)
    .WaitFor(api);

// The provinces an owner can open a centre in (`--Provinces:Offered=ON`); Alberta and Ontario when not set.
if (builder.Configuration["Provinces:Offered"] is { Length: > 0 } provinces)
{
    web.WithEnvironment("Provinces__Offered", provinces);
}

builder.Build().Run();
