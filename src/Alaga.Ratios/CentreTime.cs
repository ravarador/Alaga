using System.Collections.Concurrent;
using Alaga.Ratios.Localization;

namespace Alaga.Ratios;

/// <summary>
/// The time zones Canadian centres use (Alberta plan, task 1). A centre keeps an IANA id such as
/// "America/Edmonton"; every screen, rule, email and tablet asks here for that zone, so none of
/// them depends on how current the machine's own time data is.
/// <para>
/// In 2026 Alberta, British Columbia, Manitoba, the Northwest Territories and northwestern Ontario
/// stopped changing their clocks: on November 1 they stayed where they were. A Windows server
/// without the October 2026 update, or an old tablet, still puts a Calgary centre an hour early
/// from November to March. So each zone is checked against what its clocks showed in July and in
/// December 2026; where the machine is wrong, or doesn't know the zone, Alaga uses its own
/// definition, and the status page says the server's data is old (<see cref="OldOnThisMachine"/>).
/// </para>
/// <para>
/// Sources: the IANA time zone database, release 2026f, with its notes on each place; and the
/// National Research Council's list of Canada's time zones, for their names
/// (https://nrc.canada.ca/en/certifications-evaluations-standards/canadas-official-time/time-zones-daylight-saving-time,
/// checked December 22, 2026).
/// </para>
/// </summary>
public static class CentreTime
{
    /// <summary>Whether a place changes its clocks in March and November.</summary>
    private enum Clocks
    {
        /// <summary>Forward an hour on the second Sunday of March, back on the first Sunday of November.</summary>
        Change,

        /// <summary>The same time all year, since before Alaga existed.</summary>
        NeverChange,

        /// <summary>Changed until 2026, then kept summer time: no change on November 1, 2026.</summary>
        StoppedIn2026,
    }

    /// <summary>What a time is called there, in English and in French.</summary>
    private sealed record Label(string English, string French);

    /// <summary>
    /// A place's clocks: how far they were from UTC in July and in December 2026 (both in the past,
    /// so a later law can't make them wrong), and what the time is called. <paramref name="Winter"/>
    /// is the name of the hour-earlier time clocks went back to, where they did.
    /// </summary>
    private sealed record Place(double July, double December, Clocks Clocks, Label Now, Label? Winter = null);

    private static readonly Label Eastern = new("EST", "HNE");
    private static readonly Label EasternSummer = new("EDT", "HAE");
    private static readonly Label Central = new("CST", "HNC");
    private static readonly Label CentralSummer = new("CDT", "HAC");
    private static readonly Label Mountain = new("MST", "HNR");
    private static readonly Label MountainSummer = new("MDT", "HAR");
    private static readonly Label Pacific = new("PST", "HNP");
    private static readonly Label Atlantic = new("AST", "HNA");
    private static readonly Label AtlanticSummer = new("ADT", "HAA");

    // The names are the NRC's. No official French abbreviation was found for Alberta, British
    // Columbia, the Northwest Territories or Yukon, so in French their names are in words.
    private static readonly Dictionary<string, Place> Places = new(StringComparer.Ordinal)
    {
        ["America/St_Johns"] = new(-2.5, -3.5, Clocks.Change, new("NDT", "HAT"), new("NST", "HNT")),
        ["America/Goose_Bay"] = new(-3, -4, Clocks.Change, AtlanticSummer, Atlantic),
        ["America/Halifax"] = new(-3, -4, Clocks.Change, AtlanticSummer, Atlantic),
        ["America/Moncton"] = new(-3, -4, Clocks.Change, AtlanticSummer, Atlantic),
        ["America/Blanc-Sablon"] = new(-4, -4, Clocks.NeverChange, Atlantic),
        ["America/Toronto"] = new(-4, -5, Clocks.Change, EasternSummer, Eastern),
        ["America/Iqaluit"] = new(-4, -5, Clocks.Change, EasternSummer, Eastern),
        ["America/Atikokan"] = new(-5, -5, Clocks.NeverChange, Eastern),
        // Manitoba and, by O. Reg. 333/26 (in force November 1, 2026), Ontario west of 90° W: UTC-5
        // all year. Ontario calls it permanent daylight saving time, so its times read CDT. Manitoba's
        // own name is Manitoba Standard Time (MBT, in French HNM): one id serves both, so when
        // Manitoba centres come, their name needs the province.
        ["America/Winnipeg"] = new(-5, -5, Clocks.StoppedIn2026, CentralSummer, Central),
        ["America/Rankin_Inlet"] = new(-5, -6, Clocks.Change, CentralSummer, Central),
        ["America/Regina"] = new(-6, -6, Clocks.NeverChange, Central),
        // Alberta Time: Official Time Act, S.A. c. O-5.7, and Order in Council 206/2026 for its name.
        ["America/Edmonton"] = new(-6, -6, Clocks.StoppedIn2026, new("ABT", "(heure de l'Alberta)"), Mountain),
        ["America/Inuvik"] = new(-6, -6, Clocks.StoppedIn2026, new("NTT", "(heure des Territoires du Nord-Ouest)"), Mountain),
        ["America/Cambridge_Bay"] = new(-6, -7, Clocks.Change, MountainSummer, Mountain),
        ["America/Vancouver"] = new(-7, -7, Clocks.StoppedIn2026, new("PCT", "(heure du Pacifique)"), Pacific),
        ["America/Dawson_Creek"] = new(-7, -7, Clocks.NeverChange, Mountain),
        ["America/Whitehorse"] = new(-7, -7, Clocks.NeverChange, new("YST", "(heure du Yukon)")),
    };

    // Windows's own names for the zones it added in October 2026. A Windows machine that has them
    // is current even if its table of IANA names still points Edmonton at the old "Mountain
    // Standard Time". The Northwest Territories use Alberta's.
    private static readonly Dictionary<string, string> WindowsNames = new(StringComparer.Ordinal)
    {
        ["America/Edmonton"] = "Alberta Standard Time",
        ["America/Inuvik"] = "Alberta Standard Time",
        ["America/Vancouver"] = "British Columbia Standard Time",
        ["America/Winnipeg"] = "Manitoba Standard Time",
    };

    private static readonly DateTimeOffset InJuly = new(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset InDecember = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTime LastHourOf2026 = new(2026, 12, 31, 23, 30, 0);

    private static readonly ConcurrentDictionary<string, TimeZoneInfo> Found = new(StringComparer.Ordinal);

    /// <summary>The IANA ids of the zones Canadian centres use, east to west.</summary>
    public static IReadOnlyCollection<string> Ids => Places.Keys;

    /// <summary>
    /// The zones this machine's own time data has wrong or doesn't have, by IANA id. Empty on a
    /// current machine. Alaga shows the right time in them all the same.
    /// </summary>
    public static IReadOnlyList<string> OldOnThisMachine => OldOn(ThisMachine);

    /// <summary>
    /// The zone with this IANA id, with its clocks right from 2021 on, longer than Alaga has kept
    /// records. An id outside Canada is looked up on the machine; one it doesn't know throws, as
    /// <see cref="TimeZoneInfo"/> does.
    /// </summary>
    public static TimeZoneInfo Zone(string id) => ZoneOrNull(id) ?? TimeZoneInfo.FindSystemTimeZoneById(id);

    /// <summary>The zone with this id, or null when neither Alaga nor the machine knows it.</summary>
    public static TimeZoneInfo? ZoneOrNull(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return Places.ContainsKey(id) ? Found.GetOrAdd(id, known => Find(known, ThisMachine)) : ThisMachine(id);
    }

    /// <summary>The date in this zone at a moment: a centre's own "today".</summary>
    public static DateOnly DayAt(DateTimeOffset moment, string id) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, Zone(id)).DateTime);

    /// <summary>
    /// What the time is called in a zone at a moment: "EST", "ABT", or in French "HNE",
    /// "(heure de l'Alberta)". A zone Alaga has no name for shows its id.
    /// </summary>
    public static string NameAt(TimeZoneInfo zone, DateTimeOffset moment)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (!Places.TryGetValue(zone.Id, out var place))
        {
            return zone.Equals(TimeZoneInfo.Utc) ? "UTC" : zone.Id;
        }
        // The hour-earlier time clocks go back to in winter, or went back to until 2026.
        var name = place.Winter is { } winter && zone.GetUtcOffset(moment) < TimeSpan.FromHours(place.July) ? winter : place.Now;
        return Dates.IsFrench ? name.French : name.English;
    }

    /// <summary>
    /// The zone for one of <see cref="Ids"/> on a machine with this time data (an id to a zone, or
    /// null): the machine's own when it is right, otherwise Alaga's.
    /// </summary>
    public static TimeZoneInfo Find(string id, Func<string, TimeZoneInfo?> machine) =>
        machine(id) is { } zone && zone.Id == id && IsCurrent(zone, Places[id]) && IsRightAtNewYear(zone, Places[id])
            ? zone
            : Define(id, Places[id]);

    /// <summary>The zones a machine with this time data has wrong or doesn't have.</summary>
    public static IReadOnlyList<string> OldOn(Func<string, TimeZoneInfo?> machine) =>
        [.. Places.Where(p => !Knows(p.Key, p.Value, machine)).Select(p => p.Key)];

    private static bool Knows(string id, Place place, Func<string, TimeZoneInfo?> machine) =>
        machine(id) is { } zone && IsCurrent(zone, place)
        || WindowsNames.TryGetValue(id, out var windowsName) && machine(windowsName) is { } windowsZone && IsCurrent(windowsZone, place);

    private static TimeZoneInfo? ThisMachine(string id) => TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : null;

    private static bool IsCurrent(TimeZoneInfo zone, Place place) =>
        zone.GetUtcOffset(InJuly) == TimeSpan.FromHours(place.July)
        && zone.GetUtcOffset(InDecember) == TimeSpan.FromHours(place.December);

    // Windows keeps the 2026 changes as one rule for 2026 and another from 2027, and .NET can be an
    // hour out where the two meet (https://github.com/dotnet/runtime/issues/136894).
    private static bool IsRightAtNewYear(TimeZoneInfo zone, Place place)
    {
        var december = TimeSpan.FromHours(place.December);
        var newYear = new DateTimeOffset(2027, 1, 1, 0, 30, 0, december);
        return zone.GetUtcOffset(LastHourOf2026) == december
            && zone.GetUtcOffset(newYear) == december
            && zone.GetUtcOffset(newYear.AddHours(-1)) == december;
    }

    /// <summary>
    /// Alaga's own definition of a zone, right from 2021: clocks change at 2:00 in the morning on the
    /// second Sunday of March and the first Sunday of November. Yukon stopped changing its clocks in
    /// 2020, and Newfoundland changed its own at a minute past midnight until 2011, so earlier years
    /// can be wrong.
    /// </summary>
    private static TimeZoneInfo Define(string id, Place place)
    {
        var hour = TimeSpan.FromHours(1);
        var twoInTheMorning = new DateTime(1, 1, 1, 2, 0, 0);
        var forward = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(twoInTheMorning, 3, 2, DayOfWeek.Sunday);
        var back = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(twoInTheMorning, 11, 1, DayOfWeek.Sunday);
        // .NET applies a rule to whole years, so 2026 has one of its own: summer time from March
        // until the new year, when the zone's own offset, the same time, takes over.
        var newYear = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 0, 0, 0), 1, 1);
        TimeZoneInfo.AdjustmentRule[] rules = place.Clocks switch
        {
            Clocks.Change => [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2007, 1, 1), DateTime.MaxValue.Date, hour, forward, back)],
            Clocks.StoppedIn2026 =>
            [
                TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2007, 1, 1), new DateTime(2025, 12, 31), hour, forward, back, -hour),
                TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), hour, forward, newYear, -hour),
            ],
            _ => [],
        };
        return TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromHours(place.December), id, id, id, rules);
    }
}
