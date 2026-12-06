using Alaga.Ratios.Localization;

namespace Alaga.Shared;

/// <summary>
/// Times are stored in UTC and shown in the centre's time zone. Until centres exist (Milestone 0.3)
/// everything shows in Ontario time.
/// </summary>
public static class DisplayTime
{
    private const string OntarioZoneId = "America/Toronto";

    public static readonly TimeZoneInfo DefaultTimeZone =
        TimeZoneInfo.TryFindSystemTimeZoneById(OntarioZoneId, out var zone) ? zone : TimeZoneInfo.Utc;

    /// <summary>For example "November 3, 2026 at 2:04 PM EST", or in French "3 novembre 2026 à 14 h 04 HNE".</summary>
    public static string Format(DateTimeOffset utc, TimeZoneInfo? timeZone = null)
    {
        var zone = timeZone ?? DefaultTimeZone;
        var local = TimeZoneInfo.ConvertTime(utc, zone);
        return Dates.Format(local, "MMMM d, yyyy 'at' h:mm tt") + " " + Abbreviation(zone, local);
    }

    private static string Abbreviation(TimeZoneInfo zone, DateTimeOffset local)
    {
        if (zone == TimeZoneInfo.Utc)
        {
            return "UTC";
        }

        if (zone.HasSameRules(DefaultTimeZone) && DefaultTimeZone != TimeZoneInfo.Utc)
        {
            // In French, heure avancée / normale de l'Est (Claude's French, to be reviewed with the rest).
            return zone.IsDaylightSavingTime(local)
                ? (Dates.IsFrench ? "HAE" : "EDT")
                : (Dates.IsFrench ? "HNE" : "EST");
        }

        return zone.Id;
    }
}
