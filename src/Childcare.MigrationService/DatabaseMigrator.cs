using System.Diagnostics;
using System.Reflection;
using Childcare.Data;
using Childcare.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Childcare.MigrationService;

/// <summary>
/// Runs once each time the Aspire host starts: brings the database schema up to date,
/// records the start, then stops. The API waits for it to finish before starting.
/// </summary>
public class DatabaseMigrator(
    IServiceProvider serviceProvider,
    IHostApplicationLifetime lifetime,
    TimeProvider timeProvider,
    ILogger<DatabaseMigrator> logger) : BackgroundService
{
    public const string ActivitySourceName = "Childcare.MigrationService";
    private static readonly ActivitySource ActivitySource = new(ActivitySourceName);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var activity = ActivitySource.StartActivity("Migrating database", ActivityKind.Client);

        try
        {
            using var scope = serviceProvider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ChildcareDbContext>();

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
        }
        catch (Exception ex)
        {
            activity?.AddException(ex);
            logger.LogError(ex, "Database migration failed");
            Environment.ExitCode = 1;
        }

        lifetime.StopApplication();
    }
}
