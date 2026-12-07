using Alaga.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Data.Platform;

/// <summary>Uptime as the status page shows it: the share of minutes the website was up.</summary>
/// <param name="MeasuredSinceUtc">The first minute measured, or null before the first.</param>
/// <param name="LastBeatUtc">The latest minute the website was up.</param>
/// <param name="Last24Hours">Percent of the last 24 hours, or null when no minute of it was measured yet.</param>
/// <param name="Last30Days">Percent of the last 30 days, likewise.</param>
public sealed record UptimeSummary(DateTimeOffset? MeasuredSinceUtc, DateTimeOffset? LastBeatUtc, double? Last24Hours, double? Last30Days);

/// <summary>
/// How uptime is measured (Milestone 4.5, task 2, "The status page shows current uptime"). The
/// website records each minute it is running and reaches its database (<see cref="UptimeBeat"/>);
/// uptime over a period is the share of its whole minutes, since measuring began, that have one.
/// A deploy, a restart or the server being off all count as down. Alaga measures itself, so when
/// the whole server is off the status page is off too; an outside monitor would see that.
/// </summary>
public static class UptimeRules
{
    /// <summary>How long beats are kept: the longest period shown, with room to spare.</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(90);

    public static readonly TimeSpan Day = TimeSpan.FromHours(24);

    public static readonly TimeSpan Month = TimeSpan.FromDays(30);

    /// <summary>The minute <paramref name="time"/> falls in, in UTC.</summary>
    public static DateTimeOffset Minute(DateTimeOffset time)
    {
        var utc = time.ToUniversalTime();
        return new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, 0, TimeSpan.Zero);
    }

    /// <summary>
    /// The whole minutes to count for the <paramref name="period"/> before <paramref name="nowUtc"/>:
    /// from its start, or from the first minute measured if later, up to the current minute,
    /// which isn't over yet. Empty before anything was measured.
    /// </summary>
    public static (DateTimeOffset From, DateTimeOffset Until) Window(TimeSpan period, DateTimeOffset nowUtc, DateTimeOffset? firstBeatUtc)
    {
        var until = Minute(nowUtc);
        if (firstBeatUtc is not { } first)
        {
            return (until, until);
        }
        var from = Minute(nowUtc - period);
        return (first > from ? Minute(first) : from, until);
    }

    /// <summary>
    /// <paramref name="upMinutes"/> as a percent of the minutes from <paramref name="from"/> to
    /// <paramref name="until"/>, rounded down to two decimals so it never reads better than it was;
    /// null when there are none.
    /// </summary>
    public static double? Percent(int upMinutes, DateTimeOffset from, DateTimeOffset until)
    {
        var minutes = (int)(until - from).TotalMinutes;
        if (minutes <= 0)
        {
            return null;
        }
        var up = Math.Clamp(upMinutes, 0, minutes);
        return Math.Floor(up * 10_000.0 / minutes) / 100;
    }

    /// <summary>The website's uptime at <paramref name="nowUtc"/>, read from its beats.</summary>
    public static async Task<UptimeSummary> ReadAsync(AlagaDbContext db, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        var beats = db.UptimeBeats.AsNoTracking();
        var first = await beats.OrderBy(b => b.MinuteUtc).Select(b => (DateTimeOffset?)b.MinuteUtc).FirstOrDefaultAsync(cancellationToken);
        var last = await beats.OrderByDescending(b => b.MinuteUtc).Select(b => (DateTimeOffset?)b.MinuteUtc).FirstOrDefaultAsync(cancellationToken);

        async Task<double?> OverAsync(TimeSpan period)
        {
            var (from, until) = Window(period, nowUtc, first);
            var up = await beats.CountAsync(b => b.MinuteUtc >= from && b.MinuteUtc < until, cancellationToken);
            return Percent(up, from, until);
        }

        return new UptimeSummary(first, last, await OverAsync(Day), await OverAsync(Month));
    }

    /// <summary>
    /// Records that the website is up in the minute of <paramref name="nowUtc"/>, once however
    /// often it is called, and forgets beats older than <see cref="KeptFor"/>.
    /// </summary>
    public static async Task RecordAsync(AlagaDbContext db, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        var minute = Minute(nowUtc);
        if (!await db.UptimeBeats.AnyAsync(b => b.MinuteUtc == minute, cancellationToken))
        {
            db.UptimeBeats.Add(new UptimeBeat { MinuteUtc = minute });
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // Another copy of the website may have recorded the same minute first; if not, it's a real failure.
                db.ChangeTracker.Clear();
                if (!await db.UptimeBeats.AsNoTracking().AnyAsync(b => b.MinuteUtc == minute, cancellationToken))
                {
                    throw;
                }
            }
        }
        var oldest = minute - KeptFor;
        await db.UptimeBeats.Where(b => b.MinuteUtc < oldest).ExecuteDeleteAsync(cancellationToken);
    }
}
