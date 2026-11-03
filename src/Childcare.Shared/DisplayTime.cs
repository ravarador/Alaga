using System.Globalization;

namespace Childcare.Shared;

/// <summary>
/// Times are stored in UTC and shown in the centre's time zone. Until centres exist (Milestone 0.3)
/// everything shows in Ontario time.
/// </summary>
public static class DisplayTime
{
    private const string OntarioZoneId = "America/Toronto";

    public static readonly TimeZoneInfo DefaultTimeZone =
        TimeZoneInfo.TryFindSystemTimeZoneById(OntarioZoneId, out var zone) ? zone : TimeZoneInfo.Utc;

    /// <summary>For example "November 3, 2026 at 2:04 PM EST".</summary>
    public static string Format(DateTimeOffset utc, TimeZoneInfo? timeZone = null)
    {
        var zone = timeZone ?? DefaultTimeZone;
        var local = TimeZoneInfo.ConvertTime(utc, zone);
        return local.ToString("MMMM d, yyyy 'at' h:mm tt", CultureInfo.InvariantCulture) + " " + Abbreviation(zone, local);
    }

    private static string Abbreviation(TimeZoneInfo zone, DateTimeOffset local)
    {
        if (zone == TimeZoneInfo.Utc)
        {
            return "UTC";
        }

        if (zone.HasSameRules(DefaultTimeZone) && DefaultTimeZone != TimeZoneInfo.Utc)
        {
            return zone.IsDaylightSavingTime(local) ? "EDT" : "EST";
        }

        return zone.Id;
    }
}
