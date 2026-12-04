using System.Globalization;

namespace Alaga.Web.Demo;

/// <summary>
/// The demo clock (Milestone 1.2, task 8; build plan, "Demo data and the demo clock"): the app's
/// <see cref="TimeProvider"/> on development and staging sites, so a tester can jump to 7:15 am or
/// 5:30 pm and try time-based rules without waiting. It is the real time moved by an
/// <see cref="Offset"/>, so it keeps running from where it was put. The whole site shares it:
/// every page, tablet, record and the audit log see the moved time. Production never registers
/// it and uses the real clock.
/// </summary>
public sealed class DemoClock(TimeProvider real) : TimeProvider
{
    /// <summary>How far from the real time the clock may be put, either way.</summary>
    public static readonly TimeSpan Furthest = TimeSpan.FromDays(366);

    /// <summary>
    /// The time zone the demo clock page uses. The demo centres are in Ontario, and so is every
    /// centre until the product leaves Ontario.
    /// </summary>
    public static TimeZoneInfo Zone => Alaga.Shared.DisplayTime.DefaultTimeZone;

    private long offsetTicks;

    /// <summary>How far the clock is from the real time; zero when it shows the real time.</summary>
    public TimeSpan Offset => TimeSpan.FromTicks(Interlocked.Read(ref offsetTicks));

    public bool IsMoved => Offset != TimeSpan.Zero;

    /// <summary>The real time, for the demo clock page.</summary>
    public DateTimeOffset RealUtcNow => real.GetUtcNow();

    public override DateTimeOffset GetUtcNow() => real.GetUtcNow() + Offset;

    /// <summary>Moves the clock to <paramref name="offset"/> from the real time.</summary>
    public void MoveBy(TimeSpan offset)
    {
        if (CheckOffset(offset) is { } problem)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset, problem);
        }
        Interlocked.Exchange(ref offsetTicks, offset.Ticks);
    }

    /// <summary>What is wrong with putting the clock <paramref name="offset"/> from the real time, or null.</summary>
    public static string? CheckOffset(TimeSpan offset) =>
        offset.Duration() > Furthest
            ? $"Choose a time within {Furthest.TotalDays:0} days of today."
            : null;

    /// <summary>For example "1 day 2 hours 5 minutes ahead of the real time", to the nearest minute.</summary>
    public static string DescribeOffset(TimeSpan offset)
    {
        var minutes = (long)Math.Round(offset.Duration().TotalMinutes);
        if (minutes == 0)
        {
            return "at the real time";
        }
        var parts = new List<string>();
        Add(minutes / (24 * 60), "day");
        Add(minutes / 60 % 24, "hour");
        Add(minutes % 60, "minute");
        return $"{string.Join(" ", parts)} {(offset > TimeSpan.Zero ? "ahead of" : "behind")} the real time";

        void Add(long count, string unit)
        {
            if (count > 0)
            {
                parts.Add($"{count} {unit}{(count == 1 ? "" : "s")}");
            }
        }
    }

    /// <summary>
    /// The UTC instant of a local date and time in <paramref name="zone"/>, or why there is none:
    /// a time skipped when the clocks go forward doesn't exist. A time that happens twice when the
    /// clocks go back is taken the first time, in daylight time.
    /// </summary>
    public static (DateTimeOffset? Utc, string? Problem) UtcFor(DateOnly date, TimeOnly time, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            var culture = CultureInfo.InvariantCulture;
            return (null, $"{time.ToString("h:mm tt", culture)} doesn't happen on {date.ToString("MMMM d", culture)}: the clocks go forward then. Choose another time.");
        }
        var offset = zone.IsAmbiguousTime(local)
            ? zone.GetAmbiguousTimeOffsets(local).Max()
            : zone.GetUtcOffset(local);
        return (new DateTimeOffset(local, offset).ToUniversalTime(), null);
    }
}
