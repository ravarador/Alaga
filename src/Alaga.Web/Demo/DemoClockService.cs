using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Demo;

/// <summary>
/// Sets the <see cref="DemoClock"/> and keeps its setting in the database, so it stays put when
/// the web app restarts. After each change the open classroom screens reload, so their day and
/// ratio windows follow the new time at once, and the scheduled report and announcement sends and
/// the start-date setup check the new time.
/// </summary>
public sealed class DemoClockService(
    IDbContextFactory<AlagaDbContext> dbFactory,
    DemoClock clock,
    CurrentUser currentUser,
    ClassroomChanges? changes = null,
    Reports.ReportSendSchedule? reportSends = null,
    Announcements.AnnouncementWake? announcements = null,
    Photos.PhotoEmailWake? photoEmails = null,
    Enrollment.EnrollmentStartWake? enrollmentStarts = null,
    Children.ChildMoveWake? childMoves = null)
{
    /// <summary>The stored setting, or null when the clock shows the real time. Also puts the clock there.</summary>
    public async Task<DemoClockSetting?> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var setting = await db.DemoClock.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        clock.MoveBy(setting is null || DemoClock.CheckOffset(setting.Offset) is not null ? TimeSpan.Zero : setting.Offset);
        return setting;
    }

    /// <summary>
    /// Puts the clock at a local date and time in <see cref="DemoClock.Zone"/>, from where it runs
    /// on. Returns why it can't, or null when it was set.
    /// </summary>
    public async Task<string?> SetAsync(DateOnly date, TimeOnly time, CancellationToken cancellationToken = default)
    {
        var (target, problem) = DemoClock.UtcFor(date, time, DemoClock.Zone);
        if (target is null)
        {
            return problem;
        }
        var realNow = clock.RealUtcNow;
        var offset = target.Value - realNow;
        if (DemoClock.CheckOffset(offset) is { } tooFar)
        {
            return tooFar;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var setting = await db.DemoClock.SingleOrDefaultAsync(cancellationToken);
        if (setting is null)
        {
            setting = new DemoClockSetting { SetBy = "" };
            db.DemoClock.Add(setting);
        }
        setting.SetAtUtc = realNow;
        setting.ShowedUtc = target.Value;
        setting.SetBy = SetByName();
        await db.SaveChangesAsync(cancellationToken);

        clock.MoveBy(offset);
        changes?.PublishAll();
        // A clock moved past a centre's send time sends its reports now, not at the next check.
        reportSends?.Nudge();
        announcements?.Nudge();
        photoEmails?.Nudge();
        // A clock moved to a child's first day sets the child up now.
        enrollmentStarts?.Nudge();
        // A clock moved to a child's first day at another centre moves them now.
        childMoves?.Nudge();
        return null;
    }

    /// <summary>Puts the clock back to the real time.</summary>
    public async Task ResetAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await db.DemoClock.ExecuteDeleteAsync(cancellationToken);
        clock.MoveBy(TimeSpan.Zero);
        changes?.PublishAll();
        reportSends?.Nudge();
        announcements?.Nudge();
        photoEmails?.Nudge();
        enrollmentStarts?.Nudge();
        childMoves?.Nudge();
    }

    private string SetByName() =>
        AlagaClaims.DisplayNameOf(currentUser.User) is { Length: > 0 } name ? name[..Math.Min(name.Length, 200)] : "Someone";
}

/// <summary>Puts the demo clock where it was left, when the web app starts.</summary>
public sealed class DemoClockLoader(IServiceScopeFactory scopes, ILogger<DemoClockLoader> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var setting = await scope.ServiceProvider.GetRequiredService<DemoClockService>().LoadAsync(cancellationToken);
            if (setting is not null)
            {
                logger.LogInformation("The demo clock is {Offset} from the real time, as {SetBy} set it", setting.Offset, setting.SetBy);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The site still runs, on the real time; setting the clock again saves it again.
            logger.LogWarning(exception, "Could not read the demo clock's setting; it shows the real time");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
