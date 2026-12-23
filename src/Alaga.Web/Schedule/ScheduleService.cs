using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.CentreCalendars;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Alaga.Web.Planner;
using Alaga.Web.Staff;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Schedule;

/// <summary>A centre whose staff schedule the person builds.</summary>
public sealed record ScheduleCentre(Guid Id, string Name);

/// <summary>A room shifts can be in.</summary>
public sealed record ScheduleRoom(Guid Id, string Name);

/// <summary>A planned shift, as the schedule shows it.</summary>
public sealed record ShiftRow(Guid Id, Guid StaffId, Guid? RoomId, string? RoomName, DateOnly Day, TimeOnly StartsAt, TimeOnly EndsAt, int BreakMinutes)
{
    /// <summary>The paid minutes: the shift less its break.</summary>
    public int Minutes => ScheduleRules.Minutes(StartsAt, EndsAt, BreakMinutes);

    /// <summary>"Busy Bees, 7:00 AM to 3:00 PM, 30 min break".</summary>
    public string Text =>
        (BreakMinutes > 0
            ? Words.Of("{0}, {1} to {2}, {3} min break", RoomName ?? Words.Of("No room"), ScheduleRules.Time(StartsAt), ScheduleRules.Time(EndsAt), BreakMinutes)
            : Words.Of("{0}, {1} to {2}", RoomName ?? Words.Of("No room"), ScheduleRules.Time(StartsAt), ScheduleRules.Time(EndsAt)));
}

/// <summary>
/// A staff member's week: their shifts and paid hours, and their first and last day at the centre
/// (null when not set).
/// </summary>
public sealed record ScheduleStaff(Guid Id, string FullName, StaffKind Kind, IReadOnlyList<ShiftRow> Shifts, DateOnly? StartDate = null, DateOnly? EndDate = null)
{
    public int Minutes => Shifts.Sum(s => s.Minutes);

    /// <summary>Whether the day is after their last day at the centre (QA BUG-005).</summary>
    public bool HasLeftBy(DateOnly day) => EndDate is { } last && day > last;

    /// <summary>Whether the day is before their first day at the centre.</summary>
    public bool HasNotStartedBy(DateOnly day) => StartDate is { } first && day < first;
}

/// <summary>A child whose family said they're away, with the days of the week shown they would have come.</summary>
public sealed record ChildAway(string Name, IReadOnlyList<DateOnly> Days);

/// <summary>
/// A centre's week, Monday to Friday, with the staff working there that week and the day today at
/// the centre; each day's ratio check (task 3), and the children it can't count, who have no usual
/// week; the time off requests waiting for a decision, and the approved time off in the week (task 5).
/// </summary>
/// <param name="ChildrenAway">The children it doesn't expect on some days of the week, as their family said (gaps in the plan, task 2).</param>
/// <param name="Calendar">What the centre's calendar has for the week (gaps in the plan, task 7).</param>
public sealed record ScheduleWeek(
    Guid CentreId, string CentreName, string Province, DateOnly Monday, DateOnly Today, IReadOnlyList<DateOnly> Days,
    IReadOnlyList<ScheduleRoom> Rooms, IReadOnlyList<ScheduleStaff> Staff,
    IReadOnlyList<DayCheck> Checks, IReadOnlyList<string> Uncounted,
    IReadOnlyList<TimeOffRow> Waiting, IReadOnlyList<TimeOffRow> TimeOff, IReadOnlyList<ChildAway> ChildrenAway, CentreCalendar Calendar)
{
    public IEnumerable<ShiftRow> Shifts => Staff.SelectMany(s => s.Shifts);

    /// <summary>Whether the staff member has approved time off that day.</summary>
    public bool IsOff(Guid staffId, DateOnly day) => TimeOff.Any(t => t.StaffId == staffId && t.Covers(day));

    /// <summary>The shifts on approved time off: gaps to fill.</summary>
    public IEnumerable<ShiftRow> Gaps => Shifts.Where(s => IsOff(s.StaffId, s.Day) && !IsAway(s.StaffId, s.Day));

    /// <summary>
    /// Whether the staff member doesn't work at the centre that day: it is after their last day, or
    /// before their first (QA BUG-005). A shift then is a gap the ratio check leaves out.
    /// </summary>
    public bool IsAway(Guid staffId, DateOnly day) =>
        Staff.FirstOrDefault(s => s.Id == staffId) is { } member && (member.HasLeftBy(day) || member.HasNotStartedBy(day));

    /// <summary>The shifts on days the staff member doesn't work at the centre: to remove.</summary>
    public IEnumerable<ShiftRow> Away => Shifts.Where(s => IsAway(s.StaffId, s.Day));
}

/// <summary>What copying a week's shifts gave.</summary>
/// <param name="ClosedDays">The days the centre is closed, which got none: whoever works then, on a training day say, is planned by hand.</param>
public sealed record CopiedShifts(int Count, IReadOnlyList<DateOnly> ClosedDays);

/// <summary>A shift to plan. A null room is a shift in no room.</summary>
public sealed record ShiftInput(Guid? StaffId, DateOnly? Day, Guid? RoomId, TimeOnly? StartsAt, TimeOnly? EndsAt, int? BreakMinutes);

/// <summary>The rules for planning shifts (Milestone 3.4, task 2).</summary>
public static class ScheduleRules
{
    public static string Time(TimeOnly time) => Dates.Format(time, "h:mm tt");

    /// <summary>What the hours of a day's ratio check show, with the rule they are checked by.</summary>
    public static string CheckNote(string province) => province switch
    {
        Provinces.Ontario => Words.Of("Each hour shows the most children expected from their usual weeks, and the fewest staff scheduled who count toward the ratio (O. Reg. 137/15, s. 8 and Schedule 1). A break isn't placed in the day, so plan cover for it."),
        Provinces.Alberta => Words.Of("Each hour shows the most children expected from their usual weeks, and the fewest staff scheduled who count toward the ratio (Alta. Reg. 143/2008, Schedule 1, ss. 27 to 28). A break isn't placed in the day, so plan cover for it."),
        _ => Words.Of("Each hour shows the most children expected from their usual weeks, and the fewest staff scheduled who count toward the ratio. A break isn't placed in the day, so plan cover for it."),
    };

    /// <summary>Paid minutes: from start to end, less the break.</summary>
    public static int Minutes(TimeOnly startsAt, TimeOnly endsAt, int breakMinutes) =>
        (int)(endsAt - startsAt).TotalMinutes - breakMinutes;

    /// <summary>"7 h 30 min", "8 h", "0 h".</summary>
    public static string Hours(int minutes) =>
        minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";

    /// <summary>What is wrong with a shift to plan, in the form's order, or nothing.</summary>
    /// <param name="member">The staff member chosen, or null when none is (or they aren't at this centre).</param>
    /// <param name="sameDay">Their other shifts that day.</param>
    public static IReadOnlyList<string> Check(ShiftInput input, StaffMember? member, IReadOnlyCollection<ShiftRow> sameDay, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(sameDay);
        var problems = new List<string>();
        if (member is null)
        {
            problems.Add(Words.Of("Choose who works."));
        }
        if (input.Day is not { } day)
        {
            problems.Add(Words.Of("Choose the day."));
        }
        else if (day < today)
        {
            problems.Add(Words.Of("That day has passed: plan from today on."));
        }
        else if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            problems.Add(Words.Of("Choose a weekday."));
        }
        else if (member is not null && (member.StartDate > day || member.EndDate < day))
        {
            problems.Add(Words.Of("{0} doesn't work here on {1}.", member.FullName, PlannerRules.Day(day)));
        }
        if (input.StartsAt is not { } starts || input.EndsAt is not { } ends)
        {
            problems.Add(Words.Of("Enter when the shift starts and ends."));
            return problems;
        }
        if (starts >= ends)
        {
            problems.Add(Words.Of("The shift must start before it ends."));
            return problems;
        }
        if (input.BreakMinutes is not { } breakMinutes || breakMinutes < 0 || breakMinutes >= (ends - starts).TotalMinutes)
        {
            problems.Add(Words.Of("The break must be 0 or more minutes, and shorter than the shift."));
        }
        if (member is not null && sameDay.FirstOrDefault(s => s.StartsAt < ends && starts < s.EndsAt) is { } overlap)
        {
            problems.Add(Words.Of("{0} already works {1} to {2} that day.", member.FullName, Time(overlap.StartsAt), Time(overlap.EndsAt)));
        }
        return problems;
    }
}

/// <summary>
/// Staff schedules (Milestone 3.4, task 2): the centre's managers (owners, regional managers and
/// directors, as for staff records, <see cref="StaffAccess"/>) plan a week of shifts, Monday to
/// Friday, as the planner does (weekends are a known gap). Rows go through the tenant-scoped
/// context, so they stay in the organisation and land in the audit log.
/// </summary>
public sealed class ScheduleService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string CentreNotFound = "That centre wasn't found.";

    public const string ShiftNotFound = "That shift wasn't found.";

    public const string ShiftPassed = "That shift's day has passed, so it stays as it was.";

    /// <summary>The centres whose schedule the person builds, by name.</summary>
    public async Task<IReadOnlyList<ScheduleCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = await db.Centres.AsNoTracking().Select(c => new { c.Id, c.Name }).ToListAsync(cancellationToken);
        return centres.Where(c => StaffAccess.CanManage(currentUser.User, c.Id))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new ScheduleCentre(c.Id, c.Name))
            .ToList();
    }

    /// <summary>
    /// A centre's week, the one <paramref name="day"/> is in (next week when null, as schedules are
    /// built ahead), or null when the centre isn't the person's to schedule.
    /// </summary>
    public async Task<ScheduleWeek?> WeekAsync(Guid centreId, DateOnly? day, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return null;
        }
        var today = TodayAt(centre.TimeZoneId);
        var monday = PlannerRules.MondayOf(day ?? today.AddDays(7));
        var friday = monday.AddDays(PlannerRules.DaysShown - 1);
        var rooms = await db.Rooms.AsNoTracking().Where(r => r.CentreId == centreId)
            .OrderBy(r => r.Name)
            .Select(r => new ScheduleRoom(r.Id, r.Name))
            .ToListAsync(cancellationToken);
        var shifts = await ShiftsAsync(db, centreId, monday, friday, cancellationToken);
        // Task 5: requests still waiting, whatever their week, and the approved time off in this one.
        var waiting = (await TimeOffService.RequestsAsync(db,
                r => r.CentreId == centreId && r.State == TimeOffState.Requested && r.LastDay >= today, cancellationToken))
            .OrderBy(r => r.FirstDay).ThenBy(r => r.RequestedAtUtc).ToList();
        var timeOff = (await TimeOffService.RequestsAsync(db,
                r => r.CentreId == centreId && r.State == TimeOffState.Approved && r.FirstDay <= friday && r.LastDay >= monday, cancellationToken))
            .OrderBy(r => r.FirstDay).ThenBy(r => r.StaffName, StringComparer.CurrentCultureIgnoreCase).ToList();
        var staff = await db.Staff.AsNoTracking()
            .Where(s => s.CentreId == centreId && (s.StartDate == null || s.StartDate <= friday) && (s.EndDate == null || s.EndDate >= monday))
            .Select(s => new { s.Id, s.FullName, s.Kind, s.StartDate, s.EndDate })
            .ToListAsync(cancellationToken);
        // Anyone with a shift that week is listed, even if their dates changed since.
        var listed = staff.Select(s => s.Id).ToHashSet();
        var others = shifts.Where(s => !listed.Contains(s.StaffId)).Select(s => s.StaffId).Distinct().ToList();
        if (others.Count > 0)
        {
            staff.AddRange(await db.Staff.AsNoTracking().Where(s => others.Contains(s.Id)).Select(s => new { s.Id, s.FullName, s.Kind, s.StartDate, s.EndDate }).ToListAsync(cancellationToken));
        }
        var days = Enumerable.Range(0, PlannerRules.DaysShown).Select(monday.AddDays).ToList();
        // A shift on approved time off is a gap: nobody works it, so the ratio check doesn't count it.
        // Nor does it count a shift after the staff member's last day, or before their first (QA BUG-005).
        var dates = staff.ToDictionary(s => s.Id, s => (s.StartDate, s.EndDate));
        var worked = shifts
            .Where(s => !timeOff.Any(t => t.StaffId == s.StaffId && t.Covers(s.Day)))
            .Where(s => !dates.TryGetValue(s.StaffId, out var d) || !(d.StartDate > s.Day || d.EndDate < s.Day))
            .ToList();
        var calendar = await CalendarService.OfAsync(db, centreId, monday, friday, cancellationToken);
        var (checks, uncounted, away) = await CheckAsync(db, centre, days, worked, calendar, cancellationToken);
        return new ScheduleWeek(centreId, centre.Name, centre.Province, monday, today, days,
            rooms,
            staff.OrderBy(s => s.FullName, StringComparer.CurrentCultureIgnoreCase)
                .Select(s => new ScheduleStaff(s.Id, s.FullName, s.Kind, shifts.Where(x => x.StaffId == s.Id).OrderBy(x => x.Day).ThenBy(x => x.StartsAt).ToList(), s.StartDate, s.EndDate))
                .ToList(),
            checks, uncounted, waiting, timeOff, away, calendar);
    }

    /// <summary>
    /// Task 3: each day's ratio check, from the children's usual weeks, the centre's calendar and the
    /// shifts, with the rule pack in force on the Monday; and the children with a room who have no usual week, or whose family
    /// said they're away on a day they usually come, by name.
    /// </summary>
    private static async Task<(IReadOnlyList<DayCheck> Checks, IReadOnlyList<string> Uncounted, IReadOnlyList<ChildAway> Away)> CheckAsync(
        AlagaDbContext db, CentreRow centre, IReadOnlyList<DateOnly> days, IReadOnlyList<ShiftRow> shifts, CentreCalendar calendar, CancellationToken cancellationToken)
    {
        var rooms = (await db.Rooms.AsNoTracking().Where(r => r.CentreId == centre.Id).OrderBy(r => r.Name).ToListAsync(cancellationToken))
            .Select(r => new CheckRoom(r.Id, r.Name, r.AgeGroup, r.LicensedCapacity,
                r is { RestPeriodStartsAt: { } starts, RestPeriodMinutes: { } minutes } ? new RestPeriod(starts, minutes) : null))
            .ToList();
        var children = await db.Children.AsNoTracking()
            .Where(c => c.CentreId == centre.Id && c.RoomId != null)
            .Select(c => new { c.Id, c.FirstName, c.PreferredName, c.LastName, c.RoomId, c.DateOfBirth, c.StartDate })
            .ToListAsync(cancellationToken);
        var weeks = await ChildScheduleService.AllAsync(db, children.Select(c => c.Id).ToList(), cancellationToken);
        var notices = await AttendanceNoticeService.StandingAsync(db, centre.Id, days[0], days[^1], cancellationToken);
        var checkChildren = children
            .Select(c => new CheckChild($"{(string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName)} {c.LastName}",
                c.RoomId, c.DateOfBirth, c.StartDate, weeks.GetValueOrDefault(c.Id) ?? [], AttendanceNoticeRules.AwayDays([.. notices[c.Id]], days[0], days[^1])))
            .ToList();
        var away = checkChildren.Select(c => new ChildAway(c.Name, c.AwayOn(days, calendar))).Where(c => c.Days.Count > 0).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var uncounted = checkChildren.Where(c => c.Weeks.Count == 0).Select(c => c.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        var staffIds = shifts.Select(s => s.StaffId).Distinct().ToList();
        var staff = await db.Staff.AsNoTracking().Where(s => staffIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, cancellationToken);
        // For the rules about who is on duty (Alberta): when each person's first aid certificate runs out.
        var firstAidUntil = StaffService.AsksWhoIsOnDuty(centre.Province)
            ? await db.StaffCredentials.AsNoTracking()
                .Where(c => staffIds.Contains(c.StaffMemberId) && c.Kind == StaffCredentialKind.FirstAid && c.ExpiresOn != null)
                .GroupBy(c => c.StaffMemberId)
                .Select(g => new { g.Key, Until = g.Max(c => c.ExpiresOn) })
                .ToDictionaryAsync(x => x.Key, x => x.Until, cancellationToken)
            : [];
        var checkShifts = shifts
            .Where(s => staff.ContainsKey(s.StaffId))
            .Select(s => (Shift: s, Member: staff[s.StaffId]))
            .Select(x => new CheckShift(
                x.Member.FullName, x.Member.Kind, StaffQualifications.IsQualified(x.Member.Qualification), x.Shift.RoomId, x.Shift.Day, x.Shift.StartsAt, x.Shift.EndsAt,
                IsAdult: x.Member.IsAdult(x.Shift.Day),
                HasFirstAid: firstAidUntil.GetValueOrDefault(x.Member.Id) is { } until && until >= x.Shift.Day,
                Supervises: x.Member.Kind == StaffKind.Supervisor || x.Member.StandsInForSupervisor))
            .ToList();
        var pack = await db.RulePacks.AsNoTracking()
            .Include(p => p.RatioRules)
            .Where(p => p.Province == centre.Province && p.EffectiveFrom <= days[0] && (p.EffectiveTo == null || p.EffectiveTo >= days[0]))
            .OrderByDescending(p => p.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken);
        if (pack is null || rooms.Count == 0)
        {
            return ([], uncounted, away);
        }
        var rules = GuardRuleBook.ToGuardRules(pack, pack.RatioRules);
        var programDay = new ProgramDay(centre.OpensAt, centre.ClosesAt, centre.IsOpen24Hours);
        return (days.Select(d => ScheduleCheck.Check(d, programDay, rooms, checkChildren, checkShifts, rules, calendar)).ToList(), uncounted, away);
    }

    /// <summary>Plans a shift at a centre. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> AddAsync(Guid centreId, ShiftInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return [Words.Of(CentreNotFound)];
        }
        var member = input.StaffId is { } staffId
            ? await db.Staff.AsNoTracking().SingleOrDefaultAsync(s => s.Id == staffId && s.CentreId == centreId, cancellationToken)
            : null;
        var problems = new List<string>();
        if (input.RoomId is { } roomId && !await db.Rooms.AnyAsync(r => r.Id == roomId && r.CentreId == centreId, cancellationToken))
        {
            problems.Add(Words.Of("Choose a room at this centre, or no room."));
        }
        var sameDay = member is not null && input.Day is { } day
            ? (await ShiftsAsync(db, centreId, day, day, cancellationToken)).Where(s => s.StaffId == member.Id).ToList()
            : [];
        problems.InsertRange(0, ScheduleRules.Check(input, member, sameDay, TodayAt(centre.TimeZoneId)));
        if (problems.Count == 0 && input.Day is { } offDay
            && await db.TimeOffRequests.AnyAsync(r => r.StaffMemberId == member!.Id && r.State == TimeOffState.Approved
                && r.FirstDay <= offDay && r.LastDay >= offDay, cancellationToken))
        {
            problems.Add(Words.Of("{0} has time off on {1}.", member!.FullName, PlannerRules.Day(offDay)));
        }
        if (problems.Count > 0)
        {
            return problems;
        }
        db.StaffShifts.Add(new StaffShift
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            StaffMemberId = member!.Id,
            RoomId = input.RoomId,
            Day = input.Day!.Value,
            StartsAt = input.StartsAt!.Value,
            EndsAt = input.EndsAt!.Value,
            BreakMinutes = input.BreakMinutes!.Value,
            PlannedAtUtc = time.GetUtcNow(),
            PlannedByName = NameOf(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>Takes a shift off the schedule. Null when done; otherwise why not.</summary>
    public async Task<string?> RemoveAsync(Guid shiftId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var shift = await db.StaffShifts.SingleOrDefaultAsync(s => s.Id == shiftId, cancellationToken);
        if (shift is null || await CentreAsync(db, shift.CentreId, cancellationToken) is not { } centre)
        {
            return Words.Of(ShiftNotFound);
        }
        if (shift.Day < TodayAt(centre.TimeZoneId))
        {
            return Words.Of(ShiftPassed);
        }
        db.StaffShifts.Remove(shift);
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <summary>
    /// Copies the week before's shifts into the week <paramref name="monday"/> starts, for the days
    /// from today on, for staff still working there that day with no shift that day yet and not on approved time off. None
    /// for a day the centre is closed. Null when the centre isn't the person's to schedule.
    /// </summary>
    public async Task<CopiedShifts?> CopyWeekBeforeAsync(Guid centreId, DateOnly monday, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return null;
        }
        monday = PlannerRules.MondayOf(monday);
        var friday = monday.AddDays(PlannerRules.DaysShown - 1);
        var today = TodayAt(centre.TimeZoneId);
        var before = await db.StaffShifts.AsNoTracking()
            .Where(s => s.CentreId == centreId && s.Day >= monday.AddDays(-7) && s.Day <= friday.AddDays(-7))
            .ToListAsync(cancellationToken);
        var taken = (await db.StaffShifts.AsNoTracking()
                .Where(s => s.CentreId == centreId && s.Day >= monday && s.Day <= friday)
                .Select(s => new { s.StaffMemberId, s.Day })
                .ToListAsync(cancellationToken))
            .Select(s => (s.StaffMemberId, s.Day))
            .ToHashSet();
        var staff = await db.Staff.AsNoTracking().Where(s => s.CentreId == centreId)
            .ToDictionaryAsync(s => s.Id, s => (s.StartDate, s.EndDate), cancellationToken);
        // Task 5: no shift is copied onto approved time off.
        var timeOff = await db.TimeOffRequests.AsNoTracking()
            .Where(r => r.CentreId == centreId && r.State == TimeOffState.Approved && r.FirstDay <= friday && r.LastDay >= monday)
            .Select(r => new { r.StaffMemberId, r.FirstDay, r.LastDay })
            .ToListAsync(cancellationToken);
        var calendar = await CalendarService.OfAsync(db, centreId, monday, friday, cancellationToken);
        var now = time.GetUtcNow();
        var name = NameOf();
        var copied = 0;
        var closed = new SortedSet<DateOnly>();
        foreach (var shift in before)
        {
            var day = shift.Day.AddDays(7);
            if (day >= today && calendar.IsClosed(day))
            {
                closed.Add(day);
                continue;
            }
            if (day < today || taken.Contains((shift.StaffMemberId, day))
                || !staff.TryGetValue(shift.StaffMemberId, out var dates) || dates.StartDate > day || dates.EndDate < day
                || timeOff.Any(t => t.StaffMemberId == shift.StaffMemberId && t.FirstDay <= day && day <= t.LastDay))
            {
                continue;
            }
            db.StaffShifts.Add(new StaffShift
            {
                Id = Guid.NewGuid(),
                OrganisationId = shift.OrganisationId,
                CentreId = centreId,
                StaffMemberId = shift.StaffMemberId,
                RoomId = shift.RoomId,
                Day = day,
                StartsAt = shift.StartsAt,
                EndsAt = shift.EndsAt,
                BreakMinutes = shift.BreakMinutes,
                PlannedAtUtc = now,
                PlannedByName = name,
            });
            copied++;
        }
        await db.SaveChangesAsync(cancellationToken);
        return new CopiedShifts(copied, [.. closed]);
    }

    /// <summary>A centre's shifts from one day to another, with their rooms' names.</summary>
    internal static async Task<List<ShiftRow>> ShiftsAsync(AlagaDbContext db, Guid centreId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var rooms = await db.Rooms.AsNoTracking().Where(r => r.CentreId == centreId).ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);
        return (await db.StaffShifts.AsNoTracking()
                .Where(s => s.CentreId == centreId && s.Day >= from && s.Day <= to)
                .ToListAsync(cancellationToken))
            .Select(s => new ShiftRow(s.Id, s.StaffMemberId, s.RoomId, s.RoomId is { } id ? rooms.GetValueOrDefault(id) : null,
                s.Day, s.StartsAt, s.EndsAt, s.BreakMinutes))
            .ToList();
    }

    private sealed record CentreRow(
        Guid Id, Guid OrganisationId, string Name, string TimeZoneId, string Province, TimeOnly? OpensAt, TimeOnly? ClosesAt, bool IsOpen24Hours);

    private async Task<CentreRow?> CentreAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new CentreRow(c.Id, c.OrganisationId, c.Name, c.TimeZoneId, c.Province, c.OpensAt, c.ClosesAt, c.IsOpen24Hours))
            .SingleOrDefaultAsync(cancellationToken);
        return centre is not null && StaffAccess.CanManage(currentUser.User, centre.Id) ? centre : null;
    }

    private DateOnly TodayAt(string timeZoneId) =>
        CentreTime.DayAt(time.GetUtcNow(), timeZoneId);

    private string NameOf()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= StaffShift.MaxNameLength ? name : name[..StaffShift.MaxNameLength];
    }
}
