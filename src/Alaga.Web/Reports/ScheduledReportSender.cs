using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Email;
using Alaga.Web.Push;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Reports;

/// <summary>
/// Wakes a background job early, before its next regular check. Waking it twice before it runs
/// wakes it once.
/// </summary>
public abstract class BackgroundWake
{
    private readonly SemaphoreSlim wake = new(0, 1);

    public void Nudge()
    {
        try
        {
            wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already woken; one wake is enough.
        }
    }

    /// <summary>Waits for a nudge or <paramref name="timeout"/>, whichever comes first: true when nudged.</summary>
    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) => wake.WaitAsync(timeout, cancellationToken);
}

/// <summary>
/// Wakes the scheduled report send early: when a centre's send time changes, or the demo clock
/// moves (Milestone 1.3, task 4). Otherwise it checks once a minute.
/// </summary>
public sealed class ReportSendSchedule : BackgroundWake
{
    /// <summary>How often the scheduled send looks for centres whose send time has passed.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);
}

/// <summary>
/// The scheduled send (Milestone 1.3, task 4): once a centre's send time has passed on its local
/// day, each child's report that has something in it and wasn't sent yet that day goes to the
/// family. A report with its first entry after the send time goes at the next check. Times follow
/// the app's clock, so in development and staging the demo clock can move past a send time.
/// Only the current day is sent: a day missed while the app was down isn't sent later.
/// </summary>
public static class ScheduledReportSending
{
    /// <summary>The name the audit log shows for the scheduled send.</summary>
    public const string ActorName = "Scheduled report send";

    /// <summary>Sends every centre's reports that are due now. Returns how many went.</summary>
    public static async Task<int> SendDueAsync(
        DbContextOptions<AlagaDbContext> options, IEmailSender email, TimeProvider time, string? linkBase, ILogger logger,
        FamilyPushQueue? push = null, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        List<(Guid Id, Guid OrganisationId, string TimeZoneId, TimeOnly SendTime)> centres;
        await using (var system = new AlagaDbContext(options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System, time))
        {
            centres = (await system.Centres.AsNoTracking()
                    .Where(c => c.ReportSendTime != null)
                    .Select(c => new { c.Id, c.OrganisationId, c.TimeZoneId, c.ReportSendTime })
                    .ToListAsync(cancellationToken))
                .Select(c => (c.Id, c.OrganisationId, c.TimeZoneId, c.ReportSendTime!.Value))
                .ToList();
        }

        var sent = 0;
        foreach (var centre in centres)
        {
            var local = TimeZoneInfo.ConvertTime(now, CentreTime.Zone(centre.TimeZoneId)).DateTime;
            if (TimeOnly.FromDateTime(local) < centre.SendTime)
            {
                continue;
            }
            try
            {
                await using var db = new AlagaDbContext(
                    options, new FixedTenantContext(TenantScope.ForOrganisation(centre.OrganisationId)), new FixedAuditActor(null, ActorName), time);
                var row = await db.Centres.AsNoTracking().SingleAsync(c => c.Id == centre.Id, cancellationToken);
                var result = await ReportSending.SendAsync(
                    db, email, row, DateOnly.FromDateTime(local), onlyChildren: null, scheduled: true, sentByUserId: null, linkBase, now, push, cancellationToken);
                sent += result.Sent;
                foreach (var problem in result.Problems)
                {
                    logger.LogWarning("Scheduled report send at centre {CentreId}: {Problem}", centre.Id, problem);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // One centre's failure mustn't stop the others' reports.
                logger.LogError(e, "Scheduled report send failed at centre {CentreId}.", centre.Id);
            }
        }
        return sent;
    }
}

/// <summary>Runs <see cref="ScheduledReportSending"/> once a minute, and when nudged.</summary>
public sealed class ScheduledReportSender(
    IServiceScopeFactory scopes, ReportSendSchedule schedule, TimeProvider time, IConfiguration configuration,
    FamilyPushQueue push, ILogger<ScheduledReportSender> logger) : BackgroundService
{
    /// <summary>The app's public address for links in scheduled emails, such as https://app.alaga.ca.</summary>
    public const string PublicBaseUrlSetting = "Alaga:PublicBaseUrl";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<AlagaDbContext>>();
                var email = scope.ServiceProvider.GetRequiredService<IEmailSender>();
                await ScheduledReportSending.SendDueAsync(options, email, time, configuration[PublicBaseUrlSetting], logger, push, stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(e, "The scheduled report send couldn't run; it tries again in a minute.");
            }

            try
            {
                await schedule.WaitAsync(ReportSendSchedule.CheckEvery, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
