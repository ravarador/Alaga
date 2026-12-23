using System.Globalization;

namespace Alaga.Ratios.Localization;

/// <summary>
/// Dates and times in the language shown now (Milestone 4.4). Code names the English pattern it
/// has always used, such as "MMMM d, yyyy"; in French the same date is written the French way
/// ("6 décembre 2026", "14 h 05"). English stays exactly as before, in the invariant culture.
/// </summary>
public static class Dates
{
    /// <summary>The French culture the app writes dates in (Canadian French).</summary>
    public static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-CA");

    /// <summary>
    /// Each English pattern the app uses, and how French writes the same thing. The spaces beside the "h"
    /// are no-break spaces, so that a time stays on one line.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> FrenchPatterns = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["MMMM d, yyyy"] = "d MMMM yyyy",
        ["MMM d, yyyy"] = "d MMM yyyy",
        ["MMMM d"] = "d MMMM",
        ["MMM d"] = "d MMM",
        ["MMMM yyyy"] = "MMMM yyyy",
        ["MMMM"] = "MMMM",
        ["dddd, MMMM d, yyyy"] = "dddd d MMMM yyyy",
        ["dddd, MMMM d"] = "dddd d MMMM",
        ["dddd, MMM d"] = "dddd d MMM",
        ["ddd, MMM d"] = "ddd d MMM",
        ["h:mm tt"] = "H\u00a0'h'\u00a0mm",
        ["h tt"] = "H\u00a0'h'",
        ["dddd, MMMM d, h:mm tt"] = "dddd d MMMM, H\u00a0'h'\u00a0mm",
        ["MMM d, h:mm tt"] = "d MMM, H\u00a0'h'\u00a0mm",
        ["MMM d, yyyy, h:mm tt"] = "d MMM yyyy, H\u00a0'h'\u00a0mm",
        ["MMMM d, yyyy 'at' h:mm tt"] = "d MMMM yyyy 'à' H\u00a0'h'\u00a0mm",
        ["MMMM d 'at' h:mm tt"] = "d MMMM 'à' H\u00a0'h'\u00a0mm",
        ["dddd, MMMM d 'at' h:mm tt"] = "dddd d MMMM 'à' H\u00a0'h'\u00a0mm",
        ["dddd, MMMM d, yyyy 'at' h:mm tt"] = "dddd d MMMM yyyy 'à' H\u00a0'h'\u00a0mm",
        ["h:mm tt 'on' dddd, MMMM d"] = "H\u00a0'h'\u00a0mm 'le' dddd d MMMM",
    };

    /// <summary>A day of the week in the language shown now: "Monday" or "lundi".</summary>
    public static string DayName(DayOfWeek day) =>
        IsFrench ? French.DateTimeFormat.GetDayName(day) : CultureInfo.InvariantCulture.DateTimeFormat.GetDayName(day);

    public static bool IsFrench => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr";

    public static string Format(DateTimeOffset value, string englishPattern) =>
        IsFrench ? value.ToString(FrenchPattern(englishPattern, value.Day), French) : value.ToString(englishPattern, CultureInfo.InvariantCulture);

    public static string Format(DateTime value, string englishPattern) =>
        IsFrench ? value.ToString(FrenchPattern(englishPattern, value.Day), French) : value.ToString(englishPattern, CultureInfo.InvariantCulture);

    public static string Format(DateOnly value, string englishPattern) =>
        IsFrench ? value.ToString(FrenchPattern(englishPattern, value.Day), French) : value.ToString(englishPattern, CultureInfo.InvariantCulture);

    public static string Format(TimeOnly value, string englishPattern) =>
        IsFrench ? value.ToString(FrenchPattern(englishPattern), French) : value.ToString(englishPattern, CultureInfo.InvariantCulture);

    // A pattern missing from the list keeps its English order with French words; a unit test
    // checks every pattern the code uses is listed.
    private static string FrenchPattern(string englishPattern) =>
        FrenchPatterns.TryGetValue(englishPattern, out var french) ? french : englishPattern;

    /// <summary>The pattern for a date, whose first of the month French writes "1er janvier".</summary>
    private static string FrenchPattern(string englishPattern, int day) =>
        day == 1 ? FrenchPattern(englishPattern).Replace("d MMM", "d'er' MMM", StringComparison.Ordinal) : FrenchPattern(englishPattern);
}
