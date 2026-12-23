using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Schedule;

namespace Alaga.Web.Claims;

/// <summary>What an educator is paid an hour from a day, before the top-up.</summary>
public sealed record WageRow(Guid Id, DateOnly StartsOn, decimal HourlyRate, bool IsSalaried, DateTimeOffset RecordedAtUtc, string RecordedByName);

/// <summary>What the claim needs to know about a staff member, beside their hours.</summary>
/// <param name="Certificates">When each certificate on file was issued, and when it ran out if it does.</param>
/// <param name="TimeOff">Their approved time off in the month.</param>
public sealed record ClaimStaffFacts(
    Guid Id, string Name, StaffKind Kind, int? Level, string? Certificate, DateOnly? EndDate,
    IReadOnlyList<(DateOnly IssuedOn, DateOnly? ExpiresOn)> Certificates,
    IReadOnlyList<WageRow> Wages, IReadOnlyList<(DateOnly FirstDay, DateOnly LastDay)> TimeOff);

/// <summary>When the centre is open, which decides the hours that can be claimed.</summary>
/// <param name="DaysWithChildren">The days at least one child was checked in.</param>
/// <param name="Calendar">The centre's own closed days and early closings (gaps in the plan, task 7).</param>
public sealed record ClaimOpening(
    TimeOnly? OpensAt, TimeOnly? ClosesAt, bool IsOpen24Hours, IReadOnlyDictionary<DateOnly, string> Holidays, IReadOnlySet<DateOnly> DaysWithChildren,
    CentreCalendar? Calendar = null)
{
    /// <summary>With no hours set, Alaga can't tell what falls outside them, so nothing does.</summary>
    public bool HasHours => IsOpen24Hours || (OpensAt is not null && ClosesAt is not null);

    /// <summary>From opening to closing on a day, which can be earlier than usual, or null when every hour counts.</summary>
    internal ClaimSpan? On(DateOnly day, TimeZoneInfo zone)
    {
        var (opens, closes) = IsOpen24Hours ? (null, null) : (OpensAt, ClosesAt);
        if (Calendar?.ClosesEarlyAt(day) is { } early)
        {
            (opens, closes) = (opens ?? TimeOnly.MinValue, early);
        }
        return opens is { } from && closes is { } until ? new ClaimSpan(TimesheetRules.UtcOf(day, from, zone), TimesheetRules.UtcOf(day, until, zone)) : null;
    }
}

/// <summary>A day behind an educator's hours: what the time clock says, and how much of it goes on the claim.</summary>
public sealed record EducatorDay(DateOnly Day, string Times, int WorkedMinutes, int ChildcareMinutes, int AdministrativeMinutes, IReadOnlyList<ClaimNote> Notes);

/// <summary>An educator's line on the claim, or, with a <paramref name="WhyNot"/>, someone who isn't on it.</summary>
/// <param name="ChildcareMinutes">The hours to type in, as the other two: after what was added by hand and the monthly limit.</param>
/// <param name="OverLimitMinutes">What the monthly limit took off.</param>
/// <param name="Wage">The one that applies on the month's last day, or on the educator's own.</param>
public sealed record ClaimEducator(
    Guid Id, string Name, StaffKind Kind, int? Level, string? Certificate, string? WhyNot,
    IReadOnlyList<EducatorDay> Days, IReadOnlyList<ClaimAdjustment> ByHand,
    int ChildcareMinutes, int AdministrativeMinutes, int VacationMinutes, int OverLimitMinutes,
    WageRow? Wage, IReadOnlyList<WageRow> Wages, IReadOnlyList<ClaimNote> Notes)
{
    public int ClaimedMinutes => ChildcareMinutes + AdministrativeMinutes + VacationMinutes;
}

/// <summary>From one moment to another.</summary>
internal readonly record struct ClaimSpan(DateTimeOffset From, DateTimeOffset To)
{
    public static int Minutes(IEnumerable<ClaimSpan> spans) => (int)Math.Floor(spans.Sum(s => (s.To - s.From).TotalMinutes));

    /// <summary>The part of this inside another, if any.</summary>
    public ClaimSpan? Inside(ClaimSpan other)
    {
        var (from, to) = (From > other.From ? From : other.From, To < other.To ? To : other.To);
        return from < to ? new ClaimSpan(from, to) : null;
    }

    /// <summary>What is left of this without the others.</summary>
    public IEnumerable<ClaimSpan> Without(IEnumerable<ClaimSpan> others)
    {
        var from = From;
        foreach (var other in others.OrderBy(o => o.From))
        {
            if (other.To <= from || other.From >= To)
            {
                continue;
            }
            if (other.From > from)
            {
                yield return new ClaimSpan(from, other.From);
            }
            from = other.To;
        }
        if (from < To)
        {
            yield return new ClaimSpan(from, To);
        }
    }
}

/// <summary>
/// Educators' hours for the monthly claim, from the time clock (Alberta plan, task 11). The rules are
/// from the Funding Guide for Early Childhood Educator Workforce Supports (April 2026), "Eligible hours"
/// and "Non-eligible hours":
/// <list type="bullet">
/// <item>Only certified, paid educators. Childcare hours are "time directly or indirectly related to
/// providing childcare" by frontline educators. Administrative hours are for program supervisors only.
/// Someone in another role, such as a cook, can be claimed only for hours "included in staff-to-child
/// ratios".</item>
/// <item>Not "statutory holidays and/or any time when the program is closed", hours outside the program's
/// operating hours (except paid staff meetings), sick time or training.</item>
/// <item>At most 181 hours a month in all, and 120 vacation hours a calendar year, for an educator on a
/// salary.</item>
/// </list>
/// <para>
/// Alaga leaves out what it can see doesn't count and says so on the day; the director adds what it can't
/// see, such as a paid staff meeting, by hand. Three readings are Claude's, listed for Ravni: a
/// supervisor's time signed in to a room is childcare and the rest administrative; a day no child was
/// checked in counts as closed, whether or not the centre's calendar has it so; and hours over the monthly
/// limit come off vacation first, then administration, as the top-up is the same for all three.
/// </para>
/// </summary>
public static class ClaimEducators
{
    public const int MaxMonthMinutes = 181 * 60;

    public const int MaxYearVacationMinutes = 120 * 60;

    /// <summary>Time in a room while not on the clock is mentioned from this many minutes: Alaga's choice, so signing in on the way to the clock isn't.</summary>
    public const int OffClockMinutes = 15;

    /// <summary>
    /// Time outside opening hours is always left out, and mentioned from this many minutes on a day:
    /// Alaga's choice, as clocking in two minutes before the doors open is nothing to read about every day.
    /// </summary>
    public const int OutsideHoursMinutes = 5;

    /// <summary>The staff whose time on the clock goes on the claim by itself. Anyone else's has to be added by hand.</summary>
    public static bool HasHoursByItself(StaffKind kind) => kind is StaffKind.Employee or StaffKind.Supervisor or StaffKind.StudentEmployee;

    /// <summary>Why someone isn't on the claim, or null when they are.</summary>
    public static string? WhyNot(StaffKind kind, int? level, bool hasByHand) => (kind, level) switch
    {
        (StaffKind.StudentOrVolunteer or StaffKind.DutyParent, _) => Words.Of("Not a paid employee"),
        (_, null) => Words.Of("No certificate, so no hours can be claimed yet"),
        _ when !HasHoursByItself(kind) && !hasByHand => Words.Of("Doesn't count toward the ratios. If they did for some hours, add those by hand"),
        _ => null,
    };

    /// <summary>The wage on a day: the latest starting on or before it, the last recorded first.</summary>
    public static WageRow? WageOn(IEnumerable<WageRow> wages, DateOnly day) =>
        wages.Where(w => w.StartsOn <= day).OrderByDescending(w => w.StartsOn).ThenByDescending(w => w.RecordedAtUtc).FirstOrDefault();

    /// <summary>"$21.50", or "21,50 $" in French.</summary>
    public static string Money(decimal amount) => Dates.IsFrench
        ? $"{amount.ToString("0.00", Dates.French)} $"
        : $"${amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>Takes a month's hours down to the limit: vacation first, then administration, then childcare.</summary>
    public static (int Childcare, int Administrative, int Vacation, int Over) Limit(int childcare, int administrative, int vacation)
    {
        var over = Math.Max(0, childcare + administrative + vacation - MaxMonthMinutes);
        var offVacation = Math.Min(over, vacation);
        var offAdministrative = Math.Min(over - offVacation, administrative);
        return (childcare - (over - offVacation - offAdministrative), administrative - offAdministrative, vacation - offVacation, over);
    }

    /// <summary>A staff member's line.</summary>
    /// <param name="days">Their days on the timesheet, of this month.</param>
    /// <param name="inRooms">When they were signed in to a room, this month.</param>
    public static ClaimEducator Line(
        ClaimStaffFacts person, IReadOnlyList<TimesheetDay> days, IReadOnlyList<RoomStretch> inRooms, IReadOnlyList<ClaimAdjustment> byHand,
        ClaimOpening opening, DateOnly month, DateOnly today, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(days);
        ArgumentNullException.ThrowIfNull(inRooms);
        ArgumentNullException.ThrowIfNull(byHand);
        ArgumentNullException.ThrowIfNull(opening);
        var lastDay = ClaimCalendar.LastDayOf(month);
        var wage = WageOn(person.Wages, person.EndDate is { } end && end < lastDay ? end : lastDay);
        var whyNot = WhyNot(person.Kind, person.Level, byHand.Count > 0);
        var counted = whyNot is null && HasHoursByItself(person.Kind) ? DaysOf(person, days, inRooms, opening, today, zone) : [];
        int ByHand(ClaimHoursKind kind) => byHand.Where(h => h.Kind == kind).Sum(h => h.Minutes);
        var (childcare, administrative, vacation, over) = Limit(
            Math.Max(0, counted.Sum(d => d.ChildcareMinutes) + ByHand(ClaimHoursKind.Childcare)),
            Math.Max(0, counted.Sum(d => d.AdministrativeMinutes) + ByHand(ClaimHoursKind.Administrative)),
            Math.Max(0, ByHand(ClaimHoursKind.Vacation)));
        var line = new ClaimEducator(
            person.Id, person.Name, person.Kind, person.Level, person.Certificate, whyNot, counted, byHand,
            childcare, administrative, vacation, over, wage, person.Wages, []);
        return whyNot is null ? line with { Notes = Notes(person, line, month) } : line;
    }

    /// <summary>The timesheet's days, and those someone was in a room without ever clocking in.</summary>
    private static List<EducatorDay> DaysOf(
        ClaimStaffFacts person, IReadOnlyList<TimesheetDay> days, IReadOnlyList<RoomStretch> inRooms, ClaimOpening opening, DateOnly today, TimeZoneInfo zone)
    {
        var rooms = inRooms.ToLookup(r => TimesheetRules.LocalDay(r.FromUtc, zone));
        var worked = days.Where(d => d.FirstIn is not null || d.Problems.Count > 0).ToDictionary(d => d.Day);
        return worked.Keys.Concat(rooms.Select(r => r.Key)).Distinct().Order()
            .Select(day => worked.TryGetValue(day, out var sheet)
                ? DayOf(person, sheet, inRooms, [.. rooms[day]], opening, today, zone)
                : new EducatorDay(day, "", 0, 0, 0,
                    [new(Words.Of("In a room ({0}) without clocking in, so not counted", RoomTimes(rooms[day], zone)), ToCheck: true)]))
            .ToList();
    }

    private static EducatorDay DayOf(
        ClaimStaffFacts person, TimesheetDay sheet, IReadOnlyList<RoomStretch> everyRoom, IReadOnlyList<RoomStretch> rooms, ClaimOpening opening, DateOnly today,
        TimeZoneInfo zone)
    {
        // Still on the clock today isn't a mistake yet.
        var notes = sheet.Problems.Select(p => new ClaimNote(p, ToCheck: sheet.Day != today)).ToList();
        var counted = new List<ClaimSpan>();
        var leftOut = new List<(string Why, bool ToCheck, int MentionedFrom, ClaimSpan Span)>();
        foreach (var (day, span) in sheet.Stretches
            .SelectMany(s => new ClaimSpan(s.InUtc, s.OutUtc).Without(s.Breaks.Select(b => new ClaimSpan(b.FromUtc, b.ToUtc))))
            .SelectMany(s => ByDay(s, zone)))
        {
            if (opening.Holidays.TryGetValue(day, out var holiday))
            {
                leftOut.Add((Words.Of("General holiday ({0})", Words.Of(holiday)), false, 1, span));
            }
            else if (!IsCertifiedOn(person, day))
            {
                leftOut.Add((Words.Of("Not certified that day"), false, 1, span));
            }
            else if (!opening.DaysWithChildren.Contains(day))
            {
                // With the closing in the calendar there is nothing to look into.
                leftOut.Add(opening.Calendar?.Closing(day) is { } closing
                    ? (CalendarWords.What(closing), false, 1, span)
                    : (Words.Of("No child was checked in that day"), true, 1, span));
            }
            else if (opening.On(day, zone) is { } open)
            {
                if (span.Inside(open) is { } inside)
                {
                    counted.Add(inside);
                }
                leftOut.AddRange(span.Without([open]).Select(s => (Words.Of("Outside opening hours"), false, OutsideHoursMinutes, s)));
            }
            else
            {
                counted.Add(span);
            }
        }
        // The timesheet's minutes are what everything has to add up to. The spans are only a part of a
        // minute away from them, so what they leave over goes with the last reason.
        var total = leftOut.Count == 0 ? sheet.WorkedMinutes : counted.Count == 0 ? 0 : Math.Min(sheet.WorkedMinutes, ClaimSpan.Minutes(counted));
        var rest = sheet.WorkedMinutes - total;
        var reasons = leftOut.GroupBy(l => (l.Why, l.ToCheck, l.MentionedFrom)).ToList();
        foreach (var reason in reasons)
        {
            var minutes = reason == reasons[^1] ? rest : Math.Min(rest, ClaimSpan.Minutes(reason.Select(r => r.Span)));
            rest -= minutes;
            if (minutes >= reason.Key.MentionedFrom)
            {
                notes.Add(new(Words.Of("{0}: {1} left out", reason.Key.Why, ClaimCalendar.Hours(minutes)), reason.Key.ToCheck));
            }
        }

        // An overnight stretch in a room can have begun the day before.
        var inRooms = counted.SelectMany(c => everyRoom.Select(r => c.Inside(SpanOf(r, zone))).OfType<ClaimSpan>()).ToList();
        var childcare = person.Kind == StaffKind.Supervisor ? Math.Min(total, ClaimSpan.Minutes(inRooms)) : total;
        if (sheet.Problems.Count == 0)
        {
            var onTheClock = sheet.Stretches.Select(s => new ClaimSpan(s.InUtc, s.OutUtc)).ToList();
            var offTheClock = ClaimSpan.Minutes(rooms.Where(r => r.ToUtc is not null).SelectMany(r => SpanOf(r, zone).Without(onTheClock)));
            if (offTheClock >= OffClockMinutes)
            {
                notes.Add(new(Words.Of("In a room for {0} while not on the clock, which isn't counted", ClaimCalendar.Hours(offTheClock)), ToCheck: true));
            }
            if (person.Kind != StaffKind.Supervisor && total > 0 && inRooms.Count == 0)
            {
                notes.Add(new(Words.Of("Not signed in to any room. If it was training, take the hours off by hand"), ToCheck: true));
            }
        }
        return new EducatorDay(sheet.Day, TimesOf(sheet, zone), sheet.WorkedMinutes, childcare, total - childcare, notes);
    }

    private static List<ClaimNote> Notes(ClaimStaffFacts person, ClaimEducator line, DateOnly month)
    {
        var notes = new List<ClaimNote>();
        if (person.Certificates.Count == 0)
        {
            notes.Add(new(Words.Of("No certificate on file. Record it on their page, so an inspector can see it."), ToCheck: true));
        }
        if (line.Wage is null)
        {
            notes.Add(new(Words.Of("No wage recorded. The claim asks for it."), ToCheck: true));
        }
        else if (line.Wage.StartsOn > month && WageOn(person.Wages, line.Wage.StartsOn.AddDays(-1)) is { } before && before.HourlyRate != line.Wage.HourlyRate)
        {
            notes.Add(new(Words.Of("Their wage changed on {0}. It was {1} before.", ClaimCalendar.Day(line.Wage.StartsOn), Money(before.HourlyRate))));
        }
        if (line.OverLimitMinutes > 0)
        {
            notes.Add(new(Words.Of("Only 181 hours a month can be claimed, so {0} is left out.", ClaimCalendar.Hours(line.OverLimitMinutes))));
        }
        if (line.Wage is { IsSalaried: true } && person.TimeOff.Count > 0 && line.ByHand.All(h => h.Kind != ClaimHoursKind.Vacation))
        {
            notes.Add(new(Words.Of("Approved time off: {0}. If it was paid vacation, add the hours.",
                string.Join("; ", person.TimeOff.Select(t => TimeOffRules.Days(t.FirstDay, t.LastDay)))), ToCheck: true));
        }
        return notes;
    }

    /// <summary>With no certificate on file the staff record's level is taken as it is, and the line says to record it.</summary>
    private static bool IsCertifiedOn(ClaimStaffFacts person, DateOnly day) =>
        person.Certificates.Count == 0 || person.Certificates.Any(c => c.IssuedOn <= day && (c.ExpiresOn is not { } ends || day <= ends));

    /// <summary>A stretch in a room; one that never ended is taken to last until midnight, and only the time on the clock inside it is used.</summary>
    private static ClaimSpan SpanOf(RoomStretch room, TimeZoneInfo zone) =>
        new(room.FromUtc, room.ToUtc ?? TimesheetRules.UtcOf(TimesheetRules.LocalDay(room.FromUtc, zone).AddDays(1), TimeOnly.MinValue, zone));

    /// <summary>A stretch cut at each midnight, with the day of each part.</summary>
    private static IEnumerable<(DateOnly Day, ClaimSpan Span)> ByDay(ClaimSpan span, TimeZoneInfo zone)
    {
        var from = span.From;
        while (from < span.To)
        {
            var day = TimesheetRules.LocalDay(from, zone);
            var midnight = TimesheetRules.UtcOf(day.AddDays(1), TimeOnly.MinValue, zone);
            var to = midnight < span.To ? midnight : span.To;
            yield return (day, new ClaimSpan(from, to));
            from = to;
        }
    }

    /// <summary>"7:55 AM to 4:02 PM, break 30 min".</summary>
    private static string TimesOf(TimesheetDay sheet, TimeZoneInfo zone)
    {
        var times = sheet.Stretches.Count > 0
            ? string.Join("; ", sheet.Stretches.Select(s => ClaimChildren.Times(s.InUtc, s.OutUtc, zone)))
            : ClaimChildren.Times(sheet.FirstIn, null, zone);
        return sheet.BreakMinutes > 0 ? Words.Of("{0}, break {1} min", times, sheet.BreakMinutes) : times;
    }

    private static string RoomTimes(IEnumerable<RoomStretch> rooms, TimeZoneInfo zone) =>
        string.Join("; ", rooms.Select(r => ClaimChildren.Times(r.FromUtc, r.ToUtc, zone)));
}
