using Alaga.Data.Entities;
using Alaga.Ratios;

namespace Alaga.Data.Rules;

/// <summary>
/// A centre's opening hours and a room's rest period, as the ratio guard needs them (Milestone 1.2,
/// task 1; docs/design/ratio-spec.md, R5). Each check returns the problem in words, or null.
/// Times are local times in the centre's time zone (CLAUDE.md: future local times are stored as
/// local time plus the centre's time zone).
/// </summary>
public static class OpeningHours
{
    /// <summary>Eastern time, which covers most of Ontario.</summary>
    public const string DefaultTimeZoneId = "America/Toronto";

    /// <summary>
    /// The time zones Ontario centres use: Eastern for most of the province, Central for part of
    /// the northwest. Offered as a choice rather than typed, so a typing mistake can't move a centre.
    /// Where the boundary runs isn't stored here: the owner picks the zone their clocks use.
    /// </summary>
    public static readonly IReadOnlyList<(string Id, string Name)> TimeZones =
    [
        (DefaultTimeZoneId, "Eastern time (most of Ontario)"),
        ("America/Winnipeg", "Central time (part of northwestern Ontario)"),
    ];

    // The reduced-ratio windows' values live with the ratio guard, so the setup screens and the
    // guard can't disagree (ratio-spec R5; sources and UNVERIFIED note in ReducedRatioWindows).

    /// <summary>A program that runs this long or longer gets the longer reduced-ratio windows.</summary>
    public static TimeSpan LongProgram => ReducedRatioWindows.LongProgram;

    /// <summary>The longest rest period during which a reduced ratio may apply.</summary>
    public const int MaxRestPeriodMinutes = ReducedRatioWindows.MaxRestPeriodMinutes;

    /// <summary>Age groups whose rooms may have a rest period with a reduced ratio.</summary>
    public static IReadOnlySet<AgeGroup> RestPeriodAgeGroups => ReducedRatioWindows.RestPeriodAgeGroups;

    public static string? CheckHours(TimeOnly? opensAt, TimeOnly? closesAt, bool isOpen24Hours, string? timeZoneId)
    {
        if (timeZoneId is null || !TimeZones.Any(z => z.Id == timeZoneId))
        {
            return "Choose the centre's time zone.";
        }
        if (isOpen24Hours)
        {
            return opensAt is null && closesAt is null ? null : "A 24-hour centre has no opening or closing time.";
        }
        if (opensAt is null || closesAt is null)
        {
            return "Enter both the opening and the closing time.";
        }
        if (closesAt <= opensAt)
        {
            // Overnight hours aren't modelled: a centre open past midnight is a 24-hour centre.
            return "The closing time must be later the same day than the opening time.";
        }
        return null;
    }

    /// <summary>Whether a program with these hours runs six hours a day or more (s. 8(4)).</summary>
    public static bool RunsSixHoursOrMore(TimeOnly opensAt, TimeOnly closesAt) => ReducedRatioWindows.RunsSixHoursOrMore(opensAt, closesAt);

    /// <summary>
    /// Checks a room's rest period. A rest period needs both a start and a length, or neither; is
    /// at most 2 hours; is only for toddler and preschool rooms; and falls within the centre's hours.
    /// </summary>
    public static string? CheckRestPeriod(
        AgeGroup ageGroup, TimeOnly? startsAt, int? minutes, TimeOnly? opensAt, TimeOnly? closesAt, bool isOpen24Hours)
    {
        if (startsAt is null && minutes is null)
        {
            return null;
        }
        if (startsAt is null || minutes is null)
        {
            return "Enter both when the rest period starts and how long it lasts.";
        }
        if (!RestPeriodAgeGroups.Contains(ageGroup))
        {
            return $"Only toddler and preschool rooms can have a rest period with a reduced ratio, not {AgeGroupNames.Describe(ageGroup)} rooms (O. Reg. 137/15, s. 8(4)).";
        }
        if (minutes is < 1 or > MaxRestPeriodMinutes)
        {
            return "A rest period lasts at most 2 hours (O. Reg. 137/15, s. 8(4)).";
        }
        if (isOpen24Hours)
        {
            return startsAt.Value.AddMinutes(minutes.Value) < startsAt.Value
                ? "The rest period must end the same day it starts."
                : null;
        }
        if (opensAt is null || closesAt is null)
        {
            return "Set the centre's opening hours first, on the Organisation page.";
        }
        var endsAt = startsAt.Value.AddMinutes(minutes.Value);
        if (startsAt < opensAt || endsAt > closesAt || endsAt < startsAt)
        {
            return $"The rest period must fall within the centre's hours, {opensAt:h:mm tt} to {closesAt:h:mm tt}.";
        }
        return null;
    }
}
