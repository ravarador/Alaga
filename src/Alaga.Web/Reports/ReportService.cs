using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Tablets;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Reports;

/// <summary>
/// One daily report entry as a device sends it (Milestone 1.3, task 1). The device makes
/// <paramref name="EntryId"/> and keeps it while it retries, so sending twice is safe.
/// </summary>
/// <param name="OccurredAtUtc">When it was recorded, by the device's clock.</param>
/// <param name="ReplacesEntryId">The entry this one corrects, or for a removal takes out.</param>
public sealed record ReportEntryInput(
    Guid EntryId, Guid CentreId, Guid ChildId, ReportEntryKind Kind, DateTimeOffset OccurredAtUtc,
    Guid? ReplacesEntryId = null, MealKind? Meal = null, AmountEaten? Eaten = null, string? Text = null,
    int? AmountMl = null, DateTimeOffset? StartedAtUtc = null, DateTimeOffset? EndedAtUtc = null,
    BathroomResult? Bathroom = null, Mood? Mood = null, decimal? TemperatureC = null, Supply? Supply = null,
    SleepPosition? Position = null)
{
    /// <summary>The entry as the rules see it, with its text trimmed and its temperature to one decimal place.</summary>
    public ReportEntryRecord ToRecord(DateTimeOffset receivedAtUtc) =>
        new(EntryId, ChildId, Kind, OccurredAtUtc.ToUniversalTime(), receivedAtUtc, ReplacesEntryId, Meal, Eaten,
            Text is null ? null : Text.Trim(), AmountMl, StartedAtUtc?.ToUniversalTime(), EndedAtUtc?.ToUniversalTime(),
            Bathroom, Mood, TemperatureC is { } t ? Math.Round(t, 1, MidpointRounding.AwayFromZero) : null, Supply,
            Position: Position);
}

/// <summary>One child's report on one day: their entries as they stand, in the order they happened.</summary>
public sealed record ChildReport(Guid ChildId, string ChildName, IReadOnlyList<ReportEntryRecord> Entries);

/// <summary>A centre's reports on one local day: one for each child checked in that day.</summary>
public sealed record ReportDay(Guid CentreId, DateOnly Date, TimeZoneInfo TimeZone, IReadOnlyList<ChildReport> Reports);

/// <summary>
/// Stores daily report entries and reads a centre's reports (Milestone 1.3, task 1). The same
/// people record entries as record attendance (<see cref="AttendanceService"/>): staff who see
/// children at the centre, and the centre's classroom tablets once a staff member unlocks them. A
/// child's report opens when they are checked in, so entries are taken only for a child checked
/// in that day. Entries go through the tenant-scoped context, so they stay in the organisation
/// and land in the audit log. Answers are the same as for attendance events. A supply alert wakes
/// <see cref="SupplyAlertSender"/>, which sends it to the family straight away.
/// </summary>
public sealed class ReportService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, ClassroomChanges? changes = null,
    SupplyAlertWake? supplyAlerts = null)
{
    public async Task<AttendanceResult> RecordAsync(ReportEntryInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!MayUse(input.CentreId))
        {
            return AttendanceResult.Refuse(Words.Of("You can't record daily reports at this centre."));
        }

        var now = time.GetUtcNow();
        var record = input.ToRecord(now);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.ReportEntries.AsNoTracking().SingleOrDefaultAsync(e => e.Id == input.EntryId, cancellationToken) is { } stored)
        {
            return SameEntry(stored, input.CentreId, record)
                ? new AttendanceResult(AttendanceOutcome.AlreadyStored)
                : AttendanceResult.Refuse(Words.Of("Another entry was already stored with this id."));
        }

        if (await CheckAsync(db, input.CentreId, record, now, cancellationToken) is { } problem)
        {
            return AttendanceResult.Refuse(problem);
        }

        var centre = await db.Centres.AsNoTracking().SingleAsync(c => c.Id == input.CentreId, cancellationToken);
        db.ReportEntries.Add(new ReportEntry
        {
            Id = record.Id,
            OrganisationId = centre.OrganisationId,
            CentreId = input.CentreId,
            ChildId = record.ChildId,
            Kind = record.Kind,
            ReplacesEntryId = record.ReplacesEntryId,
            Meal = record.Meal,
            Eaten = record.Eaten,
            Text = record.Text,
            AmountMl = record.AmountMl,
            StartedAtUtc = record.StartedAtUtc,
            EndedAtUtc = record.EndedAtUtc,
            Bathroom = record.Bathroom,
            Mood = record.Mood,
            TemperatureC = record.TemperatureC,
            Supply = record.Supply,
            Position = record.Position,
            OccurredAtUtc = record.OccurredAtUtc,
            ReceivedAtUtc = now,
            RecordedByUserId = AlagaClaims.UserIdOf(currentUser.User),
            TabletId = TabletClaims.TabletIdOf(currentUser.User),
            RecordedByStaffMemberId = TabletClaims.StaffMemberIdOf(currentUser.User),
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            changes?.Publish(input.CentreId);
            if (record.Kind == ReportEntryKind.SupplyAlert)
            {
                // A supply alert goes to the family now, not with the evening report (task 5).
                supplyAlerts?.Nudge();
            }
            return new AttendanceResult(AttendanceOutcome.Stored);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2627 })
        {
            // 2627: SQL Server's duplicate-key error. The same entry arrived twice at once, and the
            // other send stored it first; or the id belongs to an entry this organisation can't see.
            await using var again = await dbFactory.CreateDbContextAsync(cancellationToken);
            var other = await again.ReportEntries.AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.EntryId, cancellationToken);
            return other is not null && SameEntry(other, input.CentreId, record)
                ? new AttendanceResult(AttendanceOutcome.AlreadyStored)
                : AttendanceResult.Refuse(Words.Of("Another entry was already stored with this id."));
        }
    }

    /// <summary>
    /// A centre's reports on one local day, in the centre's time zone: a report for each child
    /// checked in that day, in name order, even with no entries yet. Corrections made on a later
    /// day still apply to the entries they correct.
    /// </summary>
    public async Task<ReportDay> DayAsync(Guid centreId, DateOnly date, CancellationToken cancellationToken = default)
    {
        if (!MayUse(centreId))
        {
            throw new AttendanceRefusedException(Words.Of("You can't see daily reports at this centre."));
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new AttendanceRefusedException(Words.Of("Centre not found."));
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var (from, until) = AttendanceService.DayInUtc(date, zone);

        var checkedIn = await CheckedInAsync(db, centreId, from, until, childId: null, cancellationToken);
        var children = await db.Children.AsNoTracking()
            .Where(c => checkedIn.Contains(c.Id))
            .Select(c => new { c.Id, Name = c.FirstName + " " + c.LastName })
            .ToListAsync(cancellationToken);

        var byChild = (await EntriesInAsync(db, centreId, from, until, cancellationToken)).ToLookup(e => e.ChildId);
        var reports = children
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new ChildReport(c.Id, c.Name, DailyReport.Current(byChild[c.Id])))
            .ToList();
        return new ReportDay(centreId, date, zone, reports);
    }

    /// <summary>
    /// Every entry recorded at the centre on one local day, with the corrections and removals of
    /// them recorded later, as stored: the room screen (task 2) works out each child's report from
    /// these and the entries it hasn't sent yet.
    /// </summary>
    public async Task<IReadOnlyList<ReportEntryRecord>> EntriesAsync(Guid centreId, DateOnly date, CancellationToken cancellationToken = default)
    {
        if (!MayUse(centreId))
        {
            throw new AttendanceRefusedException(Words.Of("You can't see daily reports at this centre."));
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new AttendanceRefusedException(Words.Of("Centre not found."));
        var (from, until) = AttendanceService.DayInUtc(date, CentreTime.Zone(centre.TimeZoneId));
        return await EntriesInAsync(db, centreId, from, until, cancellationToken);
    }

    /// <summary>The entries recorded between two instants, and every later correction of them, with who recorded each.</summary>
    internal static async Task<List<ReportEntryRecord>> EntriesInAsync(
        AlagaDbContext db, Guid centreId, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken)
    {
        var entries = await StoredAsync(db, centreId, childId: null, from, until, cancellationToken);
        var names = await RecordedByNamesAsync(db, entries, cancellationToken);
        return entries
            .OrderBy(e => e.OccurredAtUtc)
            .ThenBy(e => e.ReceivedAtUtc)
            .Select(e => e.ToRecord(names.GetValueOrDefault(e.Id)))
            .ToList();
    }

    /// <summary>One child's entries between two instants, and every later correction of them, for their family: who recorded each isn't said.</summary>
    internal static async Task<List<ReportEntryRecord>> EntriesOfAsync(
        AlagaDbContext db, Guid centreId, Guid childId, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken) =>
        (await StoredAsync(db, centreId, childId, from, until, cancellationToken)).Select(e => e.ToRecord()).ToList();

    private static async Task<List<ReportEntry>> StoredAsync(
        AlagaDbContext db, Guid centreId, Guid? childId, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken)
    {
        var inTheDay = db.ReportEntries.AsNoTracking()
            .Where(e => e.CentreId == centreId && e.OccurredAtUtc >= from && e.OccurredAtUtc < until);
        if (childId is { } child)
        {
            inTheDay = inTheDay.Where(e => e.ChildId == child);
        }
        var entries = await inTheDay.ToListAsync(cancellationToken);
        // Corrections recorded after the day, of entries in it.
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
        return entries;
    }

    /// <summary>Staff who see children at the centre, or a classroom tablet of that centre unlocked with a staff PIN.</summary>
    private bool MayUse(Guid centreId) =>
        ChildrenAccess.CanSee(currentUser.User, centreId) || TabletClaims.CentreIdOf(currentUser.User) == centreId;

    /// <summary>The children checked in at the centre between two instants, by events that weren't undone.</summary>
    internal static async Task<HashSet<Guid>> CheckedInAsync(
        AlagaDbContext db, Guid centreId, DateTimeOffset from, DateTimeOffset until, Guid? childId, CancellationToken cancellationToken)
    {
        var events = db.AttendanceEvents.AsNoTracking().Where(e => e.CentreId == centreId);
        var ids = await events
            .Where(e => e.Kind == AttendanceKind.ChildCheckedIn && e.OccurredAtUtc >= from && e.OccurredAtUtc < until)
            .Where(e => childId == null || e.ChildId == childId)
            .Where(e => !events.Any(u => u.Kind == AttendanceKind.Undone && u.UndoesEventId == e.Id))
            .Select(e => e.ChildId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        return ids.ToHashSet();
    }

    /// <summary>Who recorded each entry: the staff member who unlocked the tablet, or the signed-in account.</summary>
    private static async Task<Dictionary<Guid, string>> RecordedByNamesAsync(
        AlagaDbContext db, IReadOnlyList<ReportEntry> entries, CancellationToken cancellationToken)
    {
        var staffIds = entries.Select(e => e.RecordedByStaffMemberId).OfType<Guid>().Distinct().ToList();
        var userIds = entries.Where(e => e.RecordedByStaffMemberId is null).Select(e => e.RecordedByUserId).OfType<Guid>().Distinct().ToList();
        var staff = staffIds.Count == 0
            ? []
            : await db.Staff.AsNoTracking().Where(s => staffIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.FullName, cancellationToken);
        var users = userIds.Count == 0
            ? []
            : await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, cancellationToken);
        var names = new Dictionary<Guid, string>();
        foreach (var entry in entries)
        {
            if (entry.RecordedByStaffMemberId is { } s && staff.TryGetValue(s, out var staffName))
            {
                names[entry.Id] = staffName;
            }
            else if (entry.RecordedByUserId is { } u && users.TryGetValue(u, out var userName) && !string.IsNullOrWhiteSpace(userName))
            {
                names[entry.Id] = userName;
            }
        }
        return names;
    }

    private static bool SameEntry(ReportEntry stored, Guid centreId, ReportEntryRecord input) =>
        stored.CentreId == centreId && stored.ToRecord() with { ReceivedAtUtc = default } == input with { ReceivedAtUtc = default };

    /// <summary>What is wrong with an entry, in words, or null when it can be stored.</summary>
    private static async Task<string?> CheckAsync(
        AlagaDbContext db, Guid centreId, ReportEntryRecord entry, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (entry.OccurredAtUtc > now + AttendanceService.MaxClockAhead)
        {
            return Words.Of("The entry's time is later than now. Check the device's clock.");
        }
        if (ReportEntryRules.Check(entry) is { } problem)
        {
            return problem;
        }

        var child = await db.Children.AsNoTracking()
            .Where(c => c.Id == entry.ChildId && c.CentreId == centreId)
            .Select(c => new
            {
                Name = string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName,
                Centre = c.Centre.TimeZoneId,
                RoomAgeGroup = c.Room == null ? (AgeGroup?)null : c.Room.AgeGroup,
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (child is null)
        {
            return Words.Of("That child isn't at this centre.");
        }
        // Milestone 1.6, task 3: an infant's sleep check says how they were lying (see SleepChecks).
        var inInfantRoom = child.RoomAgeGroup is { } ageGroup && AgeGroups.IsInfant(ageGroup);
        if (entry.Kind == ReportEntryKind.SleepCheck && entry.ReplacesEntryId is null && entry.Position is null && inInfantRoom)
        {
            return Words.Of("Say how {0} was lying: on their back, side or front.", child.Name);
        }

        // The report opens at check-in: only a child checked in on the entry's day has one.
        var zone = CentreTime.Zone(child.Centre);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(entry.OccurredAtUtc, zone).DateTime);
        var (from, until) = AttendanceService.DayInUtc(day, zone);
        if ((await CheckedInAsync(db, centreId, from, until, entry.ChildId, cancellationToken)).Count == 0)
        {
            return Words.Of("{0} isn't checked in today, so their report isn't open yet.", child.Name);
        }

        if (entry.ReplacesEntryId is { } replacedId)
        {
            var replaced = await db.ReportEntries.AsNoTracking()
                .Where(e => e.Id == replacedId && e.CentreId == centreId)
                .Select(e => new { e.ChildId, e.Kind, e.OccurredAtUtc })
                .SingleOrDefaultAsync(cancellationToken);
            if (replaced is null)
            {
                return Words.Of("The entry to change isn't stored at this centre yet.");
            }
            if (replaced.ChildId != entry.ChildId)
            {
                return Words.Of("A correction must be for the same child as the entry it changes.");
            }
            if (replaced.Kind == ReportEntryKind.Removed)
            {
                return Words.Of("A removal can't be changed. Record the entry again instead.");
            }
            if (entry.Kind != ReportEntryKind.Removed && entry.Kind != replaced.Kind)
            {
                return Words.Of("A correction must be the same kind of entry as the one it changes.");
            }
            // QA BUG-008: a sleep check is the centre's supervision record (O. Reg. 137/15, s. 33.1). It is corrected
            // or taken out only on the day it was made, with a reason, which the audit log keeps.
            if (replaced.Kind == ReportEntryKind.SleepCheck)
            {
                if (string.IsNullOrWhiteSpace(entry.Text))
                {
                    return Words.Of("Say why the sleep check is corrected.");
                }
                if (DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(replaced.OccurredAtUtc, zone).DateTime) != day)
                {
                    return Words.Of("A sleep check can be corrected only on the day it was made.");
                }
                if (entry.Kind == ReportEntryKind.SleepCheck && entry.Position is null && inInfantRoom)
                {
                    return Words.Of("Say how {0} was lying: on their back, side or front.", child.Name);
                }
            }
            else if (entry.Kind == ReportEntryKind.Removed && entry.Text is not null)
            {
                return Words.Of("A {0} entry carries something it doesn't use.", "removal");
            }
        }
        return null;
    }
}
