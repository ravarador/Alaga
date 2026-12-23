using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Children;
using Alaga.Web.Safety;
using Alaga.Web.Schedule;

namespace Alaga.Web.Claims;

/// <summary>Something to know about a line or a day of the claim. One <paramref name="ToCheck"/> is listed at the top of the page too.</summary>
public sealed record ClaimNote(string Text, bool ToCheck = false);

/// <summary>Hours added to the claim by hand, or taken off it, with the reason.</summary>
public sealed record ClaimAdjustment(Guid Id, ClaimHoursKind Kind, int Minutes, string Reason, DateTimeOffset RecordedAtUtc, string RecordedByName);

/// <summary>A day behind a child's hours.</summary>
public sealed record ClaimDay(DateOnly Day, string Times, int Minutes, IReadOnlyList<ClaimNote> Notes);

/// <summary>
/// The hours a month a child is registered for, as the Affordability Grant sorts them (funding guide,
/// June 2026, table 1): 100 or more, 50 to 99, or fewer, which it doesn't pay for.
/// </summary>
public enum RegistrationBand
{
    Under50,
    From50To99,
    From100,
}

/// <summary>What the claim needs to know about a child, beside their attendance.</summary>
/// <param name="Name">Their full name as registered, which is how the province's portal has it.</param>
/// <param name="GoesBy">What the centre calls them, when that is something else.</param>
/// <param name="FirstDay">Their first day at this centre, if it is known.</param>
/// <param name="LastDay">Their last day here, for a child who has moved to another centre or whose last day was recorded with their billing.</param>
public sealed record ClaimChildFacts(
    Guid Id, string Name, string? GoesBy, DateOnly DateOfBirth, CareProgram? Program, DateOnly? FirstDay, DateOnly? LastDay,
    IReadOnlyList<UsualWeekRow> Weeks);

/// <summary>A child's line on the claim.</summary>
/// <param name="UsualMinutes">What their usual week makes of this month, where it says something about the grant; null where it doesn't.</param>
public sealed record ClaimChild(
    Guid Id, string Name, string? GoesBy, DateOnly DateOfBirth, CareProgram? Program, int? UsualMinutes,
    IReadOnlyList<ClaimDay> Days, IReadOnlyList<ClaimAdjustment> ByHand, IReadOnlyList<ClaimNote> Notes)
{
    /// <summary>The hours to type in.</summary>
    public int AttendedMinutes => Math.Max(0, Days.Sum(d => d.Minutes) + ByHand.Sum(h => h.Minutes));

    public int DaysAttended => Days.Count(d => d.Minutes > 0);
}

/// <summary>
/// A child's hours for the monthly claim, and whether their registration still fits (Alberta plan,
/// task 11). From the Alberta Child Care Affordability Grant Funding Guide (June 2026):
/// "Registration is based on the expected number of hours the child will attend, excluding vacation and
/// sick days"; in the first or last month, on what they "will actually attend"; and programs "must update
/// child registration records monthly" to avoid having to pay money back. A child away all month is
/// claimed with "zero attendance hours".
/// <para>
/// Alaga works the expected hours out from the usual week. Two readings are Claude's, listed for Ravni: a
/// general holiday isn't an expected day, as the centre is closed (where that decides the registration,
/// the page says so and sends the director to the Claims Unit); and a day before the first usual week on
/// file is taken to be like that week.
/// </para>
/// </summary>
public static class ClaimChildren
{
    public static RegistrationBand BandOf(int minutes) =>
        minutes >= 100 * 60 ? RegistrationBand.From100 : minutes >= 50 * 60 ? RegistrationBand.From50To99 : RegistrationBand.Under50;

    /// <summary>"100 hours or more".</summary>
    public static string Describe(RegistrationBand band) => band switch
    {
        RegistrationBand.From100 => Words.Of("100 hours or more"),
        RegistrationBand.From50To99 => Words.Of("50 to 99 hours"),
        _ => Words.Of("under 50 hours, which the grant doesn't cover"),
    };

    /// <summary>
    /// Whether the usual week can be compared with the registration. For out-of-school care the grant
    /// covers a kindergarten-age child's care "during school hours" only, and a usual week doesn't say
    /// which hours are the school's; and a preschool child needs only one hour.
    /// </summary>
    public static bool HasBands(CareProgram? program) => program == CareProgram.DayCare;

    /// <summary>The minutes a child's usual week makes from one day to another, both included, or null with no usual week on file.</summary>
    /// <param name="withHolidays">Counts the general holidays like any other day.</param>
    public static int? UsualMinutes(IReadOnlyList<UsualWeekRow> weeks, DateOnly from, DateOnly to, bool withHolidays = false)
    {
        ArgumentNullException.ThrowIfNull(weeks);
        if (weeks.Count == 0)
        {
            return null;
        }
        var (earliest, holidays) = (Earliest(weeks), Holidays(from, to));
        var total = 0;
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            total += !withHolidays && holidays.ContainsKey(day) ? 0 : MinutesOn(weeks, earliest, day);
        }
        return total;
    }

    /// <summary>The general holidays from one day to another, with their names.</summary>
    public static IReadOnlyDictionary<DateOnly, string> Holidays(DateOnly from, DateOnly to) =>
        Enumerable.Range(from.Year, Math.Max(0, to.Year - from.Year) + 1).SelectMany(AlbertaWorkingDays.Holidays).ToDictionary(h => h.Key, h => h.Value);

    /// <summary>
    /// The days from one to another that a child's family said they were away, of those they would have come:
    /// absent on these, although nobody at the centre marked them so (gaps in the plan, task 2).
    /// </summary>
    public static IEnumerable<DateOnly> AwayDays(IReadOnlyCollection<AttendanceNoticeRecord> notices, IReadOnlyList<UsualWeekRow> weeks, DateOnly from, DateOnly to)
    {
        ArgumentNullException.ThrowIfNull(weeks);
        if (weeks.Count == 0)
        {
            return [];
        }
        var (earliest, holidays) = (Earliest(weeks), Holidays(from, to));
        return AttendanceNoticeRules.AwayDays(notices, from, to).Where(day => !holidays.ContainsKey(day) && MinutesOn(weeks, earliest, day) > 0);
    }

    /// <summary>A child's line.</summary>
    /// <param name="stays">The child's own, of this month.</param>
    /// <param name="absences">The days of this month they were marked absent, or their family said they were away.</param>
    public static ClaimChild Line(
        ClaimChildFacts child, IReadOnlyCollection<ChildStay> stays, IReadOnlySet<DateOnly> absences, IReadOnlyList<ClaimAdjustment> byHand,
        DateOnly month, DateOnly today, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(child);
        ArgumentNullException.ThrowIfNull(stays);
        ArgumentNullException.ThrowIfNull(absences);
        var days = stays.Select(s => s.Day).Concat(absences).Distinct().Order()
            .Select(day => Day(day, [.. stays.Where(s => s.Day == day).OrderBy(s => s.InUtc ?? s.OutUtc)], zone))
            .ToList();
        var line = new ClaimChild(child.Id, child.Name, child.GoesBy, child.DateOfBirth, child.Program, null, days, byHand, []);
        var (from, to) = Here(child, month);
        var usual = HasBands(child.Program) && from <= to ? UsualMinutes(child.Weeks, from, to) : null;
        return line with { UsualMinutes = usual, Notes = Notes(child, line, usual, absences, month, today) };
    }

    private static ClaimDay Day(DateOnly day, IReadOnlyList<ChildStay> stays, TimeZoneInfo zone)
    {
        if (stays.Count == 0)
        {
            return new ClaimDay(day, Words.Of("Absent"), 0, []);
        }
        var notes = new List<ClaimNote>();
        if (stays.Any(s => s is { OutUtc: null, IsStillHere: false }))
        {
            notes.Add(new(Words.Of("Never checked out, so not counted"), ToCheck: true));
        }
        if (stays.Any(s => s.InUtc is null))
        {
            notes.Add(new(Words.Of("Checked out without a check-in, so not counted"), ToCheck: true));
        }
        if (stays.Any(s => s.IsStillHere))
        {
            notes.Add(new(Words.Of("Still here, so not counted yet")));
        }
        return new ClaimDay(day, string.Join("; ", stays.Select(s => Times(s.InUtc, s.OutUtc, zone))), stays.Sum(s => s.Minutes), notes);
    }

    /// <summary>"8:05 AM to 4:20 PM", "In at 8:05 AM" or "Out at 4:20 PM".</summary>
    internal static string Times(DateTimeOffset? inUtc, DateTimeOffset? outUtc, TimeZoneInfo zone) => (inUtc, outUtc) switch
    {
        ({ } from, { } to) => Words.Of("[times] {0} to {1}", TimesheetRules.Time(from, zone), TimesheetRules.Time(to, zone)),
        ({ } from, null) => Words.Of("In at {0}", TimesheetRules.Time(from, zone)),
        (null, { } to) => Words.Of("Out at {0}", TimesheetRules.Time(to, zone)),
        _ => "",
    };

    /// <summary>The part of a month the child is at this centre.</summary>
    private static (DateOnly From, DateOnly To) Here(ClaimChildFacts child, DateOnly month)
    {
        var (first, last) = (ClaimCalendar.MonthOf(month), ClaimCalendar.LastDayOf(month));
        return (child.FirstDay is { } started && started > first ? started : first, child.LastDay is { } left && left < last ? left : last);
    }

    private static List<ClaimNote> Notes(
        ClaimChildFacts child, ClaimChild line, int? usual, IReadOnlySet<DateOnly> absences, DateOnly month, DateOnly today)
    {
        var notes = new List<ClaimNote>();
        var isOver = today >= ClaimCalendar.OpensOn(month);
        if (isOver && line.AttendedMinutes == 0 && line.Days.All(d => d.Notes.Count == 0))
        {
            // Nothing below matters for a child who never came.
            return [new(Words.Of("Didn't come this month: enter 0 hours. If they have left, end their registration in the portal."), ToCheck: true)];
        }
        if (!HasBands(child.Program))
        {
            return notes;
        }
        if (usual is not { } expected)
        {
            notes.Add(new(Words.Of("No usual week on file, so Alaga can't check their registration."), ToCheck: true));
            return notes;
        }
        var band = BandOf(expected);
        var (here, until) = Here(child, month);
        var (cameFrom, cameTo) = Here(child, month.AddMonths(-1));
        var isPart = here > month || until < ClaimCalendar.LastDayOf(month);
        if (UsualMinutes(child.Weeks, here, until, withHolidays: true) is { } withHolidays && BandOf(withHolidays) != band)
        {
            notes.Add(new(Words.Of("Their usual hours come to {0} without the general holidays and {1} with them. Ask the Child Care Claims Unit at {2} whether to register them for {3} or {4}.",
                ClaimCalendar.Hours(expected), ClaimCalendar.Hours(withHolidays), ClaimCalendar.ClaimsUnitPhone, Describe(band), Describe(BandOf(withHolidays))), ToCheck: true));
        }
        else if (isPart && BandOf(UsualMinutes(child.Weeks, month, ClaimCalendar.LastDayOf(month)) ?? 0) != band)
        {
            notes.Add(new(here > month
                ? Words.Of("Started on {0}: for this month, register them for {1}.", ClaimCalendar.Day(here), Describe(band))
                : Words.Of("Left on {0}: for this month, register them for {1}.", ClaimCalendar.Day(until), Describe(band)), ToCheck: true));
        }
        else if (!isPart && cameFrom <= cameTo && UsualMinutes(child.Weeks, cameFrom, cameTo) is { } last && BandOf(last) != band)
        {
            notes.Add(new(Words.Of("Their usual hours come to {0} this month and {1} the month before: change their registration to {2}.",
                ClaimCalendar.Hours(expected), ClaimCalendar.Hours(last), Describe(band)), ToCheck: true));
        }
        if (isOver)
        {
            // Days off sick or on vacation don't change the registration, so a day marked absent counts as usual here.
            var earliest = Earliest(child.Weeks);
            var away = line.Days.Where(d => d.Minutes == 0 && absences.Contains(d.Day)).Sum(d => MinutesOn(child.Weeks, earliest, d.Day));
            if (BandOf(line.AttendedMinutes + away) < band)
            {
                notes.Add(new(Words.Of("Came {0}, less than their usual {1}, and the days marked absent don't explain it. If this is their new routine, change their usual week and their registration.",
                    ClaimCalendar.Hours(line.AttendedMinutes), ClaimCalendar.Hours(expected)), ToCheck: true));
            }
            else if (BandOf(line.AttendedMinutes) > band)
            {
                notes.Add(new(Words.Of("Came {0}, more than their usual {1}. If this is their new routine, change their usual week and their registration.",
                    ClaimCalendar.Hours(line.AttendedMinutes), ClaimCalendar.Hours(expected)), ToCheck: true));
            }
        }
        return notes;
    }

    /// <summary>The first usual week on file, which a day before it is taken to be like.</summary>
    private static UsualWeekRow Earliest(IReadOnlyList<UsualWeekRow> weeks) => weeks.OrderBy(w => w.StartsOn).ThenByDescending(w => w.RecordedAtUtc).First();

    private static int MinutesOn(IReadOnlyList<UsualWeekRow> weeks, UsualWeekRow earliest, DateOnly day) =>
        (UsualWeekRules.InForce(weeks, day) ?? earliest).On(day.DayOfWeek) is { } times ? times.Visits.Sum(v => (int)(v.Until - v.From).TotalMinutes) : 0;
}
