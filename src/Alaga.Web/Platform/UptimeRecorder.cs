using Alaga.Data;
using Alaga.Data.Platform;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Platform;

/// <summary>
/// Records each minute the website is running and reaches its database (Milestone 4.5, task 2),
/// for the uptime on the status page. It uses the real clock, not the demo clock a tester may have
/// moved, so the uptime is always about real minutes.
/// </summary>
public sealed class UptimeRecorder(IServiceScopeFactory scopeFactory, ILogger<UptimeRecorder> logger) : BackgroundService
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Every);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<AlagaDbContext>>().CreateDbContextAsync(stoppingToken);
                await UptimeRules.RecordAsync(db, TimeProvider.System.GetUtcNow(), stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The database can't be reached: the minute stays unrecorded, which is the point.
                logger.LogWarning(ex, "Could not record this minute's uptime");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
