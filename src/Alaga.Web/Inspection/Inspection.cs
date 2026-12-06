using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Identity;
using Alaga.Web.Schedule;
using Alaga.Web.Staff;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Inspection;

/// <summary>A centre the person may run the inspection dashboard for.</summary>
public sealed record InspectionCentre(Guid Id, string Name);

/// <summary>An incident report no guardian has signed.</summary>
public sealed record UnsignedIncident(
    Guid IncidentId, Guid ChildId, string ChildName, DateTimeOffset OccurredAtUtc, string Location,
    DateTimeOffset? FamilyEmailedAtUtc, int? FamilyEmailCount);

/// <summary>A gap in a sleeping child's checks, with the room whose interval it broke.</summary>
public sealed record SleepGapRow(Guid ChildId, string ChildName, string RoomName, int IntervalMinutes, SleepCheckGap Gap);

/// <summary>An infant or toddler room with no sleep check interval set.</summary>
public sealed record RoomWithoutInterval(Guid RoomId, string Name, AgeGroup AgeGroup);

/// <summary>What the inspection dashboard found for a centre and a period (Milestone 3.6, task 1).</summary>
public sealed record InspectionDashboard(
    Guid CentreId, string CentreName, string TimeZoneId, DateOnly From, DateOnly To, DateOnly Today, DateTimeOffset NowUtc,
    IReadOnlyList<UnsignedIncident> UnsignedIncidents,
    IReadOnlyList<StaffCredentialAlert> Credentials,
    IReadOnlyList<RoomWithoutInterval> RoomsWithoutInterval,
    IReadOnlyList<SleepGapRow> SleepGaps)
{
    /// <summary>Everything found: each incident, each credential, each room and each gap.</summary>
    public int Count => UnsignedIncidents.Count + Credentials.Sum(c => c.Flagged.Count) + RoomsWithoutInterval.Count + SleepGaps.Count;
}

/// <summary>
/// The rules of the inspection dashboard (Milestone 3.6, task 1). The build plan's checklist asks
/// it to list "unsigned incidents, expired checks, gaps in sleep checks". What counts as each is
/// Alaga's reading, from the records it keeps:
/// <list type="bullet">
/// <item>An incident report is unsigned while no guardian has signed it (Milestone 1.6, task 2).
/// One from today isn't listed: the family usually signs at pick-up.</item>
/// <item>A check is expired when a staff credential is missing or overdue today, by
/// <see cref="CredentialRules"/> (O. Reg. 137/15, s. 54, 58, 60 and 62); due soon isn't a gap yet.</item>
/// <item>A gap in sleep checks is any stretch of a nap longer than the room's interval with no
/// check (<see cref="SleepChecks.Gaps"/>). O. Reg. 137/15, s. 33.1(2)(a) and (c)(vi) (e-Laws, read
/// Dec 5, 2026) ask for periodic direct visual checks of each sleeping child in a licensed infant
/// or toddler age group, at the interval the centre's written sleep policy sets; so an infant or
/// toddler room with no interval set is listed too, as its checks can't be judged.</item>
/// </list>
/// </summary>
public static class InspectionRules
{
    /// <summary>The longest period the dashboard looks at: a year, which covers a licensing visit's look back. Alaga's limit.</summary>
    public const int MaxDays = 366;

    /// <summary>The period the dashboard opens on: the 30 days to today.</summary>
    public const int DefaultDays = 30;

    public static DateOnly DefaultFrom(DateOnly today) => today.AddDays(-(DefaultDays - 1));

    /// <summary>What is wrong with a period, or null.</summary>
    public static string? CheckPeriod(DateOnly? from, DateOnly? to, DateOnly today)
    {
        if (from is not { } first || to is not { } last)
        {
            return "Choose the first and last day.";
        }
        if (first > last)
        {
            return "The first day must be on or before the last.";
        }
        if (last > today)
        {
            return "The last day can't be after today.";
        }
        return last.DayNumber - first.DayNumber + 1 > MaxDays ? $"Choose a period of at most {MaxDays} days." : null;
    }

    /// <summary>The rooms whose sleeping children must be checked: infants and toddlers (s. 33.1(2)(a)).</summary>
    public static bool NeedsSleepChecks(AgeGroup ageGroup) => ageGroup is AgeGroup.Infant or AgeGroup.Toddler;

    public static string Summary(int count) => count switch
    {
        0 => "Nothing missing in these records.",
        1 => "1 thing to look at.",
        _ => $"{count} things to look at.",
    };

    public static string Day(DateOnly day) => day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    public static string Period(DateOnly from, DateOnly to) => from == to ? Day(from) : $"{Day(from)} to {Day(to)}";

    /// <summary>Where an unsigned report stands with the family.</summary>
    public static string FamilyText(UnsignedIncident incident, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(incident);
        if (incident.FamilyEmailedAtUtc is not { } emailed)
        {
            return "The family wasn't emailed; not signed.";
        }
        return incident.FamilyEmailCount is 0
            ? "No guardian has an email address, so the family wasn't emailed; not signed."
            : $"Emailed to the family {Alaga.Shared.DisplayTime.Format(emailed, zone)}; not signed.";
    }

    /// <summary>A gap, as the dashboard reads it.</summary>
    public static string GapText(SleepGapRow row, TimeZoneInfo zone, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(row);
        var gap = row.Gap;
        var minutes = (int)Math.Floor(gap.Length(nowUtc).TotalMinutes);
        var from = Time(gap.FromUtc, zone);
        var what = gap.ToUtc is { } to
            ? $"no check for {minutes} minutes, from {from} to {Time(to, zone)}"
            : $"no check since {from} ({minutes} minutes), and the nap hasn't been ended";
        return $"{Day(TimesheetRules.LocalDay(gap.Nap.StartedAtUtc!.Value, zone))}: {what}. {row.RoomName} checks every {row.IntervalMinutes} minutes.";
    }

    private static string Time(DateTimeOffset utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(utc, zone).ToString("h:mm tt", CultureInfo.InvariantCulture);
}

/// <summary>
/// The inspection dashboard (Milestone 3.6, task 1): for a centre and a period, the gaps an
/// inspector would find in its records. For the centre's managers: owners, regional managers and
/// directors.
/// </summary>
public sealed class InspectionService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    /// <summary>The centres the person manages, by name.</summary>
    public async Task<IReadOnlyList<InspectionCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = await db.Centres.AsNoTracking().Select(c => new { c.Id, c.Name }).ToListAsync(cancellationToken);
        return centres.Where(c => StaffAccess.CanManage(currentUser.User, c.Id))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new InspectionCentre(c.Id, c.Name))
            .ToList();
    }

    /// <summary>Today at a centre, for the period's default; null when the centre isn't the person's to manage.</summary>
    public async Task<DateOnly?> TodayAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var zone = await ZoneAsync(db, centreId, cancellationToken);
        return zone is null ? null : TimesheetRules.LocalDay(time.GetUtcNow(), zone);
    }

    /// <summary>
    /// What the dashboard finds at a centre from <paramref name="from"/> to <paramref name="to"/>
    /// (local days, both included); null when the centre isn't the person's to manage. The period
    /// must pass <see cref="InspectionRules.CheckPeriod"/>.
    /// </summary>
    public async Task<InspectionDashboard?> DashboardAsync(Guid centreId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new { c.Id, c.Name, c.TimeZoneId })
            .SingleOrDefaultAsync(cancellationToken);
        if (centre is null || !StaffAccess.CanManage(currentUser.User, centre.Id))
        {
            return null;
        }
        var zone = TimeZoneInfo.FindSystemTimeZoneById(centre.TimeZoneId);
        var now = time.GetUtcNow();
        var today = TimesheetRules.LocalDay(now, zone);
        if (InspectionRules.CheckPeriod(from, to, today) is { } problem)
        {
            throw new ArgumentException(problem, nameof(from));
        }
        var fromUtc = TimesheetRules.UtcOf(from, TimeOnly.MinValue, zone);
        var untilUtc = TimesheetRules.UtcOf(to.AddDays(1), TimeOnly.MinValue, zone);
        var todayUtc = TimesheetRules.UtcOf(today, TimeOnly.MinValue, zone);

        var children = await db.Children.AsNoTracking()
            .Where(c => c.CentreId == centreId)
            .Select(c => new { c.Id, c.FirstName, c.LastName, c.RoomId })
            .ToDictionaryAsync(c => c.Id, cancellationToken);
        string NameOf(Guid childId) => children.TryGetValue(childId, out var child) ? $"{child.FirstName} {child.LastName}" : "A child no longer on file";

        var incidentUntil = untilUtc < todayUtc ? untilUtc : todayUtc;
        var incidents = (await db.Incidents.AsNoTracking()
                .Where(i => i.CentreId == centreId && i.SignedAtUtc == null && i.OccurredAtUtc >= fromUtc && i.OccurredAtUtc < incidentUntil)
                .Select(i => new { i.Id, i.ChildId, i.OccurredAtUtc, i.Location, i.FamilyEmailedAtUtc, i.FamilyEmailCount })
                .ToListAsync(cancellationToken))
            .OrderByDescending(i => i.OccurredAtUtc)
            .Select(i => new UnsignedIncident(i.Id, i.ChildId, NameOf(i.ChildId), i.OccurredAtUtc, i.Location, i.FamilyEmailedAtUtc, i.FamilyEmailCount))
            .ToList();

        var credentials = (await new StaffCredentialService(dbFactory, currentUser, time).AlertsAsync(cancellationToken))
            .Where(a => a.CentreId == centreId)
            .Select(a => a with { Flagged = a.Flagged.Where(s => s.Alert is CredentialAlert.Missing or CredentialAlert.Overdue).ToList() })
            .Where(a => a.Flagged.Count > 0)
            .OrderBy(a => a.FullName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var rooms = await db.Rooms.AsNoTracking()
            .Where(r => r.CentreId == centreId)
            .Select(r => new { r.Id, r.Name, r.AgeGroup, r.SleepCheckMinutes })
            .ToDictionaryAsync(r => r.Id, cancellationToken);
        var withoutInterval = rooms.Values
            .Where(r => r.SleepCheckMinutes is null && InspectionRules.NeedsSleepChecks(r.AgeGroup))
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(r => new RoomWithoutInterval(r.Id, r.Name, r.AgeGroup))
            .ToList();

        var gaps = new List<SleepGapRow>();
        if (rooms.Values.Any(r => r.SleepCheckMinutes is not null))
        {
            var naps = await SleepRecordsAsync(db, centreId, fromUtc, untilUtc, cancellationToken);
            var rooming = await RoomingAsync(db, centreId, naps.Select(n => n.ChildId).Distinct().ToList(), fromUtc, untilUtc, cancellationToken);
            foreach (var child in naps.GroupBy(e => e.ChildId))
            {
                var report = DailyReport.Current(child);
                foreach (var nap in report.Where(e => e.Kind == ReportEntryKind.Nap && e.StartedAtUtc is { } started && started >= fromUtc && started < untilUtc))
                {
                    var started = nap.StartedAtUtc!.Value;
                    var day = TimesheetRules.LocalDay(started, zone);
                    // The room the child was checked in to, or moved to, that day before falling asleep; else their room now.
                    var presence = AttendanceReplay.Replay(rooming[(child.Key, day)].Where(e => e.OccurredAtUtc <= started));
                    var roomId = presence.Children.TryGetValue(child.Key, out var where) && where.RoomId is { } inRoom
                        ? inRoom
                        : children.GetValueOrDefault(child.Key)?.RoomId;
                    if (roomId is not { } id || !rooms.TryGetValue(id, out var room) || room.SleepCheckMinutes is not { } interval)
                    {
                        continue;
                    }
                    IReadOnlyList<ReportEntryRecord> napAndChecks = [nap, .. report.Where(e => e.Kind == ReportEntryKind.SleepCheck)];
                    gaps.AddRange(SleepChecks.Gaps(napAndChecks, interval, now)
                        .Select(g => new SleepGapRow(child.Key, NameOf(child.Key), room.Name, interval, g)));
                }
            }
        }

        return new InspectionDashboard(
            centre.Id, centre.Name, centre.TimeZoneId, from, to, today, now,
            incidents, credentials, withoutInterval,
            gaps.OrderByDescending(g => g.Gap.FromUtc).ThenBy(g => g.ChildName, StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    /// <summary>
    /// A centre's naps and sleep checks around a period (a day either side, for a nap entered
    /// late), with every correction or removal of them however late it was made: what
    /// <see cref="DailyReport.Current"/> needs.
    /// </summary>
    private static async Task<List<ReportEntryRecord>> SleepRecordsAsync(
        AlagaDbContext db, Guid centreId, DateTimeOffset fromUtc, DateTimeOffset untilUtc, CancellationToken cancellationToken)
    {
        var entries = await db.ReportEntries.AsNoTracking()
            .Where(e => e.CentreId == centreId && (e.Kind == ReportEntryKind.Nap || e.Kind == ReportEntryKind.SleepCheck)
                && e.ReplacesEntryId == null && e.OccurredAtUtc >= fromUtc.AddDays(-1) && e.OccurredAtUtc < untilUtc.AddDays(1))
            .ToListAsync(cancellationToken);
        var ids = entries.Select(e => e.Id).ToList();
        while (ids.Count > 0)
        {
            var known = entries.Select(e => e.Id).ToHashSet();
            var later = await db.ReportEntries.AsNoTracking()
                .Where(e => e.CentreId == centreId && e.ReplacesEntryId != null && ids.Contains(e.ReplacesEntryId.Value))
                .ToListAsync(cancellationToken);
            later = later.Where(e => !known.Contains(e.Id)).ToList();
            entries.AddRange(later);
            ids = later.Select(e => e.Id).ToList();
        }
        return entries.Select(e => e.ToRecord()).ToList();
    }

    /// <summary>The children's check-ins, moves and check-outs around a period, and the undos of them, by child and local day.</summary>
    private static async Task<ILookup<(Guid ChildId, DateOnly Day), AttendanceRecord>> RoomingAsync(
        AlagaDbContext db, Guid centreId, List<Guid> childIds, DateTimeOffset fromUtc, DateTimeOffset untilUtc, CancellationToken cancellationToken)
    {
        var zoneId = await db.Centres.AsNoTracking().Where(c => c.Id == centreId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var events = await db.AttendanceEvents.AsNoTracking()
            .Where(e => e.CentreId == centreId && e.ChildId != null && childIds.Contains(e.ChildId.Value)
                && e.OccurredAtUtc >= fromUtc.AddDays(-1) && e.OccurredAtUtc < untilUtc.AddDays(1))
            .Select(e => new AttendanceRecord(e.Id, e.Kind, e.OccurredAtUtc, e.ReceivedAtUtc, e.ChildId, e.StaffMemberId, e.RoomId, e.UndoesEventId))
            .ToListAsync(cancellationToken);
        // An undo may carry no child; find it by the event it takes back, and file it with that event.
        var eventIds = events.Select(e => e.Id).ToList();
        var undos = eventIds.Count == 0
            ? []
            : await db.AttendanceEvents.AsNoTracking()
                .Where(e => e.CentreId == centreId && e.Kind == AttendanceKind.Undone && e.UndoesEventId != null && eventIds.Contains(e.UndoesEventId.Value))
                .Select(e => new AttendanceRecord(e.Id, e.Kind, e.OccurredAtUtc, e.ReceivedAtUtc, e.ChildId, e.StaffMemberId, e.RoomId, e.UndoesEventId))
                .ToListAsync(cancellationToken);
        var byId = events.ToDictionary(e => e.Id);
        return events.Where(e => e.Kind != AttendanceKind.Undone)
            .Concat(undos.Select(u => u with { ChildId = byId[u.UndoesEventId!.Value].ChildId, OccurredAtUtc = byId[u.UndoesEventId!.Value].OccurredAtUtc }))
            .ToLookup(e => (e.ChildId!.Value, TimesheetRules.LocalDay(e.OccurredAtUtc, zone)));
    }

    private async Task<TimeZoneInfo?> ZoneAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var zoneId = await db.Centres.AsNoTracking().Where(c => c.Id == centreId).Select(c => c.TimeZoneId).SingleOrDefaultAsync(cancellationToken);
        return zoneId is null || !StaffAccess.CanManage(currentUser.User, centreId) ? null : TimeZoneInfo.FindSystemTimeZoneById(zoneId);
    }
}
