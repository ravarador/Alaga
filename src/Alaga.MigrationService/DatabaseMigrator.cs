using System.Diagnostics;
using System.Reflection;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Alaga.MigrationService;

/// <summary>
/// Runs once each time the Aspire host starts: brings the database schema up to date,
/// records the start, adds the demo data where it's enabled, then stops. The API waits for it
/// to finish before starting.
/// </summary>
/// <remarks>
/// The demo organisation and test logins (see <see cref="DemoData"/>) are added when
/// <c>DemoData:Enabled</c> is true, which is the default in Development. Production never gets
/// them, whatever the setting says.
/// </remarks>
public class DatabaseMigrator(
    IServiceProvider serviceProvider,
    IHostApplicationLifetime lifetime,
    IHostEnvironment environment,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<DatabaseMigrator> logger) : BackgroundService
{
    public const string ActivitySourceName = "Alaga.MigrationService";
    private static readonly ActivitySource ActivitySource = new(ActivitySourceName);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var activity = ActivitySource.StartActivity("Migrating database", ActivityKind.Client);

        try
        {
            using var scope = serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();

            // The SQL Server container can take a few seconds to accept logins after it reports healthy,
            // so run the migration inside the connection's retry strategy.
            var strategy = db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () => await db.Database.MigrateAsync(stoppingToken));

            var version = typeof(DatabaseMigrator).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

            db.PlatformStarts.Add(new PlatformStart
            {
                StartedAtUtc = timeProvider.GetUtcNow(),
                BuildVersion = version,
            });
            await strategy.ExecuteAsync(async () => await db.SaveChangesAsync(stoppingToken));

            logger.LogInformation("Database is up to date; recorded platform start for build {Version}", version);

            if (ShouldSeedDemoData())
            {
                await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync(stoppingToken);
            }
        }
        catch (Exception ex)
        {
            activity?.AddException(ex);
            logger.LogError(ex, "Database migration failed");
            Environment.ExitCode = 1;
        }

        lifetime.StopApplication();
    }

    private bool ShouldSeedDemoData()
    {
        var enabled = configuration.GetValue("DemoData:Enabled", defaultValue: environment.IsDevelopment());
        if (enabled && environment.IsProduction())
        {
            logger.LogWarning("DemoData:Enabled is set, but demo data is never added in Production");
            return false;
        }
        return enabled;
    }
}
