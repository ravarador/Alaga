namespace Alaga.Tests;

/// <summary>
/// Times a little while ago that stay on today's date at the test centres, which are in Toronto.
/// A test that checks a child in "30 minutes ago" and then reads today failed when it ran just
/// after midnight: the check-in fell on the day before. Up to 2 a.m., the times are squeezed into
/// the part of today that has passed, keeping their order; after that they are exactly as asked.
/// </summary>
public static class RecentTimes
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    /// <summary>The longest time ago this gives.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromHours(2);

    /// <summary><paramref name="ago"/> before <paramref name="now"/> (the real time when null), on the same local date.</summary>
    public static DateTimeOffset Ago(TimeSpan ago, DateTimeOffset? now = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(ago, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ago, Longest);
        var at = now ?? DateTimeOffset.UtcNow;
        var sinceMidnight = TimeZoneInfo.ConvertTime(at, Toronto).TimeOfDay;
        return sinceMidnight > Longest ? at - ago : at - sinceMidnight * (ago / Longest);
    }

    public static DateTimeOffset MinutesAgo(double minutes, DateTimeOffset? now = null) => Ago(TimeSpan.FromMinutes(minutes), now);
}
