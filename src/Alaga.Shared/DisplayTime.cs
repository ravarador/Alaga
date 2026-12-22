using Alaga.Ratios;
using Alaga.Ratios.Localization;

namespace Alaga.Shared;

/// <summary>
/// Times are stored in UTC and shown in the centre's time zone, with what the time is called there.
/// The zone is always given, so no page can show a Calgary centre's times in Toronto's by leaving
/// it out. Pages about no centre, such as the system status page, use Eastern time.
/// </summary>
public static class DisplayTime
{
    /// <summary>Eastern time, for pages about no centre.</summary>
    public static readonly TimeZoneInfo DefaultTimeZone = CentreTime.Zone("America/Toronto");

    /// <summary>
    /// For example "November 3, 2026 at 2:04 PM EST" or "… ABT" in Alberta, or in French
    /// "3 novembre 2026 à 14 h 04 HNE".
    /// </summary>
    public static string Format(DateTimeOffset utc, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(utc, zone);
        return Dates.Format(local, "MMMM d, yyyy 'at' h:mm tt") + " " + CentreTime.NameAt(zone, utc);
    }
}
