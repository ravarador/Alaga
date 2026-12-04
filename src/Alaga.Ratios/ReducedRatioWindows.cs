using Alaga.Data.Entities;

namespace Alaga.Ratios;

/// <summary>
/// When a room may run below its ratio (ratio-spec R5): O. Reg. 137/15, s. 8(4), as the Ministry's
/// Child Care Centre Licensing Manual, Part 3 sets it out
/// (https://www.ontario.ca/document/child-care-centre-licensing-manual/part-3-ratios-and-group-size,
/// read Dec 4, 2026). UNVERIFIED against the regulation text, which couldn't be read past s. 61 on
/// Dec 4, 2026; see docs/STATUS.md. How far a room may drop is rule-pack data
/// (<see cref="GuardRule.ReducedStaff"/>), not code.
/// All windows are half-open: a window from 7:00 for 90 minutes covers 7:00 up to, not including, 8:30.
/// </summary>
public static class ReducedRatioWindows
{
    /// <summary>A program that runs this long or longer gets the longer windows and a rest period.</summary>
    public static readonly TimeSpan LongProgram = TimeSpan.FromHours(6);

    /// <summary>A long program's arrival window: the first 90 minutes after opening.</summary>
    public const int LongArrivalMinutes = 90;

    /// <summary>A long program's departure window: the last 60 minutes before closing.</summary>
    public const int LongDepartureMinutes = 60;

    /// <summary>A program under six hours: the first and last 30 minutes, and no rest period.</summary>
    public const int ShortWindowMinutes = 30;

    /// <summary>The longest rest period during which a reduced ratio may apply.</summary>
    public const int MaxRestPeriodMinutes = 120;

    /// <summary>The age groups whose rooms may have a rest period with a reduced ratio.</summary>
    public static readonly IReadOnlySet<AgeGroup> RestPeriodAgeGroups = new HashSet<AgeGroup> { AgeGroup.Toddler, AgeGroup.Preschool };

    /// <summary>Whether a program with these hours runs six hours a day or more.</summary>
    public static bool RunsSixHoursOrMore(TimeOnly opensAt, TimeOnly closesAt) => closesAt - opensAt >= LongProgram;

    /// <summary>
    /// When the reduced-ratio window that <paramref name="now"/> falls in ends, or null when no
    /// window applies. Never outdoors, and never for an age group the rule pack doesn't reduce
    /// (infants and junior school age in the 2015 pack). Without opening hours there is no arrival
    /// or departure window.
    /// </summary>
    public static TimeOnly? EndOfWindow(
        GuardRule rule, ProgramDay day, RestPeriod? restPeriod, TimeOnly now, bool isOutdoors)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(day);
        if (isOutdoors || !rule.MayBeReduced)
        {
            return null;
        }

        var longProgram = day.IsOpen24Hours
            || (day.OpensAt is { } o && day.ClosesAt is { } c && RunsSixHoursOrMore(o, c));

        // A rest period: long programs and 24-hour centres only, toddler and preschool groups only.
        if (restPeriod is not null && longProgram && RestPeriodAgeGroups.Contains(rule.AgeGroup)
            && Within(now, restPeriod.StartsAt, restPeriod.EndsAt))
        {
            return restPeriod.EndsAt;
        }

        // A 24-hour centre has no arrival or departure window.
        if (day.IsOpen24Hours || day.OpensAt is not { } opensAt || day.ClosesAt is not { } closesAt)
        {
            return null;
        }

        var arrival = longProgram ? LongArrivalMinutes : ShortWindowMinutes;
        var departure = longProgram ? LongDepartureMinutes : ShortWindowMinutes;
        var arrivalEnds = opensAt.AddMinutes(arrival);
        var departureStarts = closesAt.AddMinutes(-departure);
        if (Within(now, opensAt, arrivalEnds))
        {
            return arrivalEnds;
        }
        if (Within(now, departureStarts, closesAt))
        {
            return closesAt;
        }
        return null;
    }

    private static bool Within(TimeOnly now, TimeOnly from, TimeOnly until) => now >= from && now < until;
}
