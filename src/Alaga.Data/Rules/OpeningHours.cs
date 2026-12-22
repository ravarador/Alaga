using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;

namespace Alaga.Data.Rules;

/// <summary>
/// A time zone offered to centres in a province or territory: its IANA id, and its name, with the
/// places it covers in brackets where the province has more than one.
/// </summary>
public sealed record TimeZoneChoice(string Province, string Id, string Name);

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
    /// The time zones centres use, by province, the usual one first. Offered as a choice rather than
    /// typed, so a typing mistake can't move a centre. Which places use which zone is from the IANA
    /// time zone database's notes (release 2026f) and the National Research Council's list; the
    /// owner picks the one their clocks show. What each zone's clocks do is in <see cref="CentreTime"/>.
    /// </summary>
    public static readonly IReadOnlyList<TimeZoneChoice> TimeZones =
    [
        new(Provinces.Ontario, DefaultTimeZoneId, "Eastern time (most of Ontario)"),
        // O. Reg. 333/26 (Time Act): west of 90° W, UTC-5 all year from November 1, 2026.
        new(Provinces.Ontario, "America/Winnipeg", "Central daylight time (northwestern Ontario west of 90° longitude, all year)"),
        new(Provinces.Ontario, "America/Atikokan", "Eastern standard time (Atikokan and Pickle Lake, all year)"),
        new(Provinces.Alberta, "America/Edmonton", "Alberta time"),
        new(Provinces.BritishColumbia, "America/Vancouver", "Pacific time (most of British Columbia)"),
        new(Provinces.BritishColumbia, "America/Edmonton", "Alberta time (East Kootenay and Golden)"),
        new(Provinces.BritishColumbia, "America/Dawson_Creek", "Mountain standard time (Peace River, Fort Nelson and Creston, all year)"),
        new(Provinces.Manitoba, "America/Winnipeg", "Manitoba time"),
        new(Provinces.NewBrunswick, "America/Moncton", "Atlantic time"),
        new(Provinces.NewfoundlandAndLabrador, "America/St_Johns", "Newfoundland time (Newfoundland and southeastern Labrador)"),
        new(Provinces.NewfoundlandAndLabrador, "America/Goose_Bay", "Atlantic time (most of Labrador)"),
        new(Provinces.NorthwestTerritories, "America/Inuvik", "Northwest Territories time"),
        new(Provinces.NovaScotia, "America/Halifax", "Atlantic time"),
        new(Provinces.Nunavut, "America/Iqaluit", "Eastern time (Baffin Island)"),
        new(Provinces.Nunavut, "America/Rankin_Inlet", "Central time (Kivalliq and Resolute)"),
        new(Provinces.Nunavut, "America/Cambridge_Bay", "Mountain time (Kitikmeot)"),
        new(Provinces.Nunavut, "America/Atikokan", "Eastern standard time (Coral Harbour, all year)"),
        new(Provinces.PrinceEdwardIsland, "America/Halifax", "Atlantic time"),
        new(Provinces.Quebec, "America/Toronto", "Eastern time (most of Quebec)"),
        new(Provinces.Quebec, "America/Halifax", "Atlantic time (Îles-de-la-Madeleine and Listuguj)"),
        new(Provinces.Quebec, "America/Blanc-Sablon", "Atlantic standard time (Lower North Shore, all year)"),
        new(Provinces.Saskatchewan, "America/Regina", "Saskatchewan time"),
        new(Provinces.Saskatchewan, "America/Winnipeg", "Manitoba time (Creighton and Denare Beach)"),
        new(Provinces.Yukon, "America/Whitehorse", "Yukon time"),
    ];

    /// <summary>The time zones offered to centres in a province, the usual one first.</summary>
    public static IReadOnlyList<TimeZoneChoice> TimeZonesIn(string province) => [.. TimeZones.Where(z => z.Province == province)];

    /// <summary>
    /// A zone's name without the places it covers, in the language shown now: "Eastern time",
    /// "Heure de l'Est". <paramref name="province"/> is the centre's, for a zone two provinces name
    /// differently. An id that isn't offered shows as it is.
    /// </summary>
    public static string ZoneName(string timeZoneId, string? province = null) =>
        (TimeZones.FirstOrDefault(z => z.Id == timeZoneId && z.Province == province) ?? TimeZones.FirstOrDefault(z => z.Id == timeZoneId))
            is { } choice
            ? Words.Of(choice.Name).Split(" (")[0]
            : timeZoneId;

    // The reduced-ratio windows' values live with the ratio guard, so the setup screens and the
    // guard can't disagree (ratio-spec R5; sources and UNVERIFIED note in ReducedRatioWindows).

    /// <summary>A program that runs this long or longer gets the longer reduced-ratio windows.</summary>
    public static TimeSpan LongProgram => ReducedRatioWindows.LongProgram;

    /// <summary>
    /// Whether rooms of this age group may have a rest period with a lower ratio: toddler and
    /// preschool rooms in Ontario, daycare rooms in Alberta (Alta. Reg. 143/2008, Schedule 1, s. 27(2)).
    /// </summary>
    public static bool MayHaveRestPeriod(AgeGroup ageGroup) =>
        ReducedRatioWindows.RestPeriodAgeGroups.Contains(ageGroup) || AgeGroups.ProgramOf(ageGroup) == CareProgram.DayCare;

    /// <summary>
    /// The longest rest period such a room may have, in minutes: 2 hours in Ontario, whose rules end
    /// the reduced ratio then, and Alaga's own limit in Alberta, whose rules have none.
    /// </summary>
    public static int MaxRestPeriodMinutes(AgeGroup ageGroup) =>
        AgeGroups.ProgramOf(ageGroup) is null ? ReducedRatioWindows.MaxRestPeriodMinutes : RestRatio.MaxRestPeriodMinutes;

    /// <summary>Why a centre in this province can't have these hours in this time zone, or null.</summary>
    public static string? CheckHours(TimeOnly? opensAt, TimeOnly? closesAt, bool isOpen24Hours, string? timeZoneId, string province) =>
        CheckTimeZone(timeZoneId, province) ?? CheckTimes(opensAt, closesAt, isOpen24Hours);

    /// <summary>A centre's time zone is one its province offers.</summary>
    public static string? CheckTimeZone(string? timeZoneId, string province) =>
        TimeZonesIn(province).Any(z => z.Id == timeZoneId) ? null : Words.Of("Choose the centre's time zone.");

    public static string? CheckTimes(TimeOnly? opensAt, TimeOnly? closesAt, bool isOpen24Hours)
    {
        if (isOpen24Hours)
        {
            return opensAt is null && closesAt is null ? null : Words.Of("A 24-hour centre has no opening or closing time.");
        }
        if (opensAt is null || closesAt is null)
        {
            return Words.Of("Enter both the opening and the closing time.");
        }
        if (closesAt <= opensAt)
        {
            // Overnight hours aren't modelled: a centre open past midnight is a 24-hour centre.
            return Words.Of("The closing time must be later the same day than the opening time.");
        }
        return null;
    }

    /// <summary>Whether a program with these hours runs six hours a day or more (s. 8(4)).</summary>
    public static bool RunsSixHoursOrMore(TimeOnly opensAt, TimeOnly closesAt) => ReducedRatioWindows.RunsSixHoursOrMore(opensAt, closesAt);

    /// <summary>
    /// Checks a room's rest period. A rest period needs both a start and a length, or neither; is
    /// only for rooms whose ratio is lower at rest (<see cref="MayHaveRestPeriod"/>), and no longer
    /// than <see cref="MaxRestPeriodMinutes"/>; and falls within the centre's hours.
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
            return Words.Of("Enter both when the rest period starts and how long it lasts.");
        }
        var hasPrograms = AgeGroups.ProgramOf(ageGroup) is not null;
        if (!MayHaveRestPeriod(ageGroup))
        {
            return hasPrograms
                ? Words.Of("Only daycare rooms have a rest ratio, so this room can't have a rest period (Alta. Reg. 143/2008, Schedule 1, s. 27(2)).")
                : Words.Of("Only toddler and preschool rooms can have a rest period with a reduced ratio, not {0} rooms (O. Reg. 137/15, s. 8(4)).", AgeGroupNames.Describe(ageGroup));
        }
        if (minutes < 1 || minutes > MaxRestPeriodMinutes(ageGroup))
        {
            return hasPrograms
                ? Words.Of("Enter how long the rest period lasts, from 1 to {0} minutes.", MaxRestPeriodMinutes(ageGroup))
                : Words.Of("A rest period lasts at most 2 hours (O. Reg. 137/15, s. 8(4)).");
        }
        if (isOpen24Hours)
        {
            return startsAt.Value.AddMinutes(minutes.Value) < startsAt.Value
                ? Words.Of("The rest period must end the same day it starts.")
                : null;
        }
        if (opensAt is null || closesAt is null)
        {
            return Words.Of("Set the centre's opening hours first, on the Organisation page.");
        }
        var endsAt = startsAt.Value.AddMinutes(minutes.Value);
        if (startsAt < opensAt || endsAt > closesAt || endsAt < startsAt)
        {
            return Words.Of("The rest period must fall within the centre's hours, {0} to {1}.",
                Dates.Format(opensAt.Value, "h:mm tt"), Dates.Format(closesAt.Value, "h:mm tt"));
        }
        return null;
    }
}
