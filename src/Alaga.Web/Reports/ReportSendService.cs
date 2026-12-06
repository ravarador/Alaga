using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Email;
using Alaga.Web.Identity;
using Alaga.Web.Setup;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Reports;

/// <summary>A centre whose daily reports the signed-in person sends, with its send time and today's date there.</summary>
public sealed record ReportCentre(Guid Id, string Name, string TimeZoneId, TimeOnly? SendTime, DateOnly Today);

/// <summary>One child's report today, as the Daily reports page lists it.</summary>
/// <param name="LastSentAtUtc">When it was last sent, or null when it hasn't been.</param>
/// <param name="FamilyEmails">How many guardians it would be emailed to: those who haven't turned report emails off.</param>
public sealed record ReportRow(
    Guid ChildId, string Name, int Entries, DateTimeOffset? LastSentAtUtc, bool LastSentScheduled, int FamilyEmails);

/// <summary>
/// The office side of sending daily reports (Milestone 1.3, task 4): a centre's send time, today's
/// reports and whether each was sent, and a one-tap send. Only the people who set up the centre's
/// rooms may use it (<see cref="SetupAccess.CanSendReports"/>), checked here and not only hidden.
/// </summary>
public sealed class ReportSendService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, IEmailSender email,
    ReportSendSchedule? schedule = null)
{
    public const string NotAllowed = "You can't send daily reports at this centre.";

    public async Task<IReadOnlyList<ReportCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = await db.Centres.AsNoTracking().OrderBy(c => c.Name).ToListAsync(cancellationToken);
        return centres
            .Where(c => SetupAccess.CanSendReports(currentUser.User, c.Id))
            .Select(c => new ReportCentre(c.Id, c.Name, c.TimeZoneId, c.ReportSendTime, TodayAt(c.TimeZoneId)))
            .ToList();
    }

    /// <summary>Today's reports at the centre: one for each child checked in today, in name order.</summary>
    public async Task<IReadOnlyList<ReportRow>> TodayAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        if (!SetupAccess.CanSendReports(currentUser.User, centreId))
        {
            throw new SetupRefusedException(Words.Of(NotAllowed));
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new SetupRefusedException(Words.Of(NotAllowed));
        var today = TodayAt(centre.TimeZoneId);
        var (from, until) = AttendanceService.DayInUtc(today, TimeZoneInfo.FindSystemTimeZoneById(centre.TimeZoneId));
        var ids = (await ReportService.CheckedInAsync(db, centreId, from, until, childId: null, cancellationToken)).ToList();
        var entries = (await ReportService.EntriesInAsync(db, centreId, from, until, cancellationToken)).ToLookup(e => e.ChildId);
        var children = await db.Children.AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .Select(c => new { c.Id, c.FirstName, c.PreferredName, c.LastName })
            .ToListAsync(cancellationToken);
        var sends = (await db.ReportSends.AsNoTracking()
                .Where(s => s.CentreId == centreId && s.Date == today)
                .ToListAsync(cancellationToken))
            .GroupBy(s => s.ChildId)
            .ToDictionary(g => g.Key, g => g.OrderBy(s => s.SentAtUtc).Last());
        var emails = (await db.ChildContacts.AsNoTracking()
                .Where(l => ids.Contains(l.ChildId) && l.IsGuardian && l.Pickup != PickupPermission.MayNotPickUp
                    && l.Contact.Email != null && l.Contact.Email != "" && !l.Contact.ReportEmailsOff)
                .Select(l => new { l.ChildId, l.Contact.Email })
                .ToListAsync(cancellationToken))
            .GroupBy(l => l.ChildId)
            .ToDictionary(g => g.Key, g => g.Select(l => l.Email!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        return children
            .Select(c => new
            {
                c.Id,
                Name = $"{(string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName)} {c.LastName}",
            })
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new ReportRow(
                c.Id, c.Name, DailyReport.ForFamily(entries[c.Id]).Count,
                sends.GetValueOrDefault(c.Id)?.SentAtUtc, sends.GetValueOrDefault(c.Id)?.IsScheduled ?? false,
                emails.GetValueOrDefault(c.Id)))
            .ToList();
    }

    /// <summary>Sets when the centre's reports go out each day, local time, or null to send only by hand. Returns what is wrong, or null.</summary>
    public async Task<string?> SetSendTimeAsync(Guid centreId, TimeOnly? sendTime, CancellationToken cancellationToken = default)
    {
        if (!SetupAccess.CanSendReports(currentUser.User, centreId))
        {
            return Words.Of(NotAllowed);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken);
        if (centre is null)
        {
            return Words.Of(NotAllowed);
        }
        // Whole minutes: the time box sends seconds only when asked to.
        centre.ReportSendTime = sendTime is { } at ? new TimeOnly(at.Hour, at.Minute) : null;
        await db.SaveChangesAsync(cancellationToken);
        schedule?.Nudge();
        return null;
    }

    /// <summary>
    /// Sends today's reports now: every child's that has something in it and wasn't sent yet, or
    /// one child's, even if it was sent before. <paramref name="linkBase"/> is the app's address, for the link in the email.
    /// </summary>
    public async Task<ReportSendResult> SendTodayAsync(Guid centreId, Guid? childId, string? linkBase, CancellationToken cancellationToken = default)
    {
        if (!SetupAccess.CanSendReports(currentUser.User, centreId))
        {
            throw new SetupRefusedException(Words.Of(NotAllowed));
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new SetupRefusedException(Words.Of(NotAllowed));
        return await ReportSending.SendAsync(
            db, email, centre, TodayAt(centre.TimeZoneId), childId is { } one ? [one] : null, scheduled: false,
            AlagaClaims.UserIdOf(currentUser.User), linkBase, time.GetUtcNow(), cancellationToken);
    }

    private DateOnly TodayAt(string timeZoneId) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)).DateTime);
}
