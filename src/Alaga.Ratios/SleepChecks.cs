using Alaga.Ratios.Localization;

namespace Alaga.Ratios;

/// <summary>When a sleeping child's next check is due, as the tablet shows it.</summary>
/// <param name="Nap">The nap the child is in: started, not ended.</param>
/// <param name="LastCheckUtc">The last check in this nap, or null before the first.</param>
/// <param name="DueAtUtc">The last check (or, before the first, when the child fell asleep) plus the interval.</param>
/// <param name="IsLate">The check is overdue.</param>
public sealed record SleepCheckDue(ReportEntryRecord Nap, DateTimeOffset? LastCheckUtc, DateTimeOffset DueAtUtc, bool IsLate);

/// <summary>A stretch of a nap longer than the room's interval with no sleep check (Milestone 3.6, task 1).</summary>
/// <param name="Nap">The nap it is in.</param>
/// <param name="FromUtc">The check before it or, before the first, when the child fell asleep.</param>
/// <param name="ToUtc">The next check or, after the last, when the child woke; null when the nap hasn't been ended and no check has followed.</param>
public sealed record SleepCheckGap(ReportEntryRecord Nap, DateTimeOffset FromUtc, DateTimeOffset? ToUtc)
{
    /// <summary>How long the child went unchecked, to <paramref name="nowUtc"/> when the gap hasn't closed.</summary>
    public TimeSpan Length(DateTimeOffset nowUtc) => (ToUtc ?? nowUtc) - FromUtc;
}

/// <summary>
/// Sleep checks (Milestone 1.6, task 3). A centre's sleep supervision policy says how often staff
/// look at each sleeping child of an age group; the room's setting holds that interval, and the
/// tablet asks for a check when it is due and shows one made late.
/// </summary>
/// <remarks>
/// O. Reg. 137/15, s. 33.1, read on e-Laws on Dec 5, 2026: where a child regularly sleeps at the
/// centre, staff periodically make a direct visual check of each sleeping child in a licensed
/// infant or toddler age group (s. 33.1(2)(a)), and the centre's written sleep policy says how often
/// and how the checks are recorded (s. 33.1(2)(c)(vi)). The regulation sets no interval, so each
/// room's interval is the centre's own policy, entered by its director; any room may have one. A
/// child under 12 months is placed to sleep as the Joint Statement on Safe Sleep recommends, unless
/// their physician says otherwise in writing (s. 33.1(1)); the tablet asks an infant room's checks
/// for the sleep position so that is on record.
/// </remarks>
public static class SleepChecks
{
    /// <summary>
    /// The shortest and longest interval a room may have, in minutes. They catch typing mistakes;
    /// they are this app's limits, not a regulation's.
    /// </summary>
    public const int MinIntervalMinutes = 5;

    public const int MaxIntervalMinutes = 120;

    /// <summary>What is wrong with a room's interval, or null; null means the room has no timed checks.</summary>
    public static string? CheckInterval(int? minutes) => minutes is { } m && (m < MinIntervalMinutes || m > MaxIntervalMinutes)
        ? Words.Of("Sleep checks are every {0} to {1} minutes, or leave it empty for none.", MinIntervalMinutes, MaxIntervalMinutes)
        : null;

    /// <summary>The nap a child is in at <paramref name="nowUtc"/>: the latest started by then and not ended, if any.</summary>
    public static ReportEntryRecord? CurrentNap(IEnumerable<ReportEntryRecord> report, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(report);
        return report
            .Where(e => e.Kind == ReportEntryKind.Nap && e.EndedAtUtc is null && e.StartedAtUtc is { } started && started <= nowUtc)
            .OrderBy(e => e.StartedAtUtc)
            .LastOrDefault();
    }

    /// <summary>
    /// When the next check of a sleeping child is due, and whether it is late; null when the child
    /// isn't asleep or the room has no interval. <paramref name="report"/> is the child's report as
    /// it stands (<see cref="DailyReport.Current"/>).
    /// </summary>
    public static SleepCheckDue? Due(IReadOnlyList<ReportEntryRecord> report, DateTimeOffset nowUtc, int? intervalMinutes)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (intervalMinutes is not { } minutes || CurrentNap(report, nowUtc) is not { } nap)
        {
            return null;
        }
        var started = nap.StartedAtUtc!.Value;
        var last = ChecksIn(report, started, until: null).Select(c => (DateTimeOffset?)c.OccurredAtUtc).LastOrDefault();
        var due = (last ?? started) + TimeSpan.FromMinutes(minutes);
        return new SleepCheckDue(nap, last, due, nowUtc > due);
    }

    /// <summary>
    /// The checks made later than the interval after the one before them in the same nap (or,
    /// for the first, after the child fell asleep).
    /// </summary>
    public static IReadOnlySet<Guid> Late(IReadOnlyList<ReportEntryRecord> report, int? intervalMinutes)
    {
        ArgumentNullException.ThrowIfNull(report);
        var late = new HashSet<Guid>();
        if (intervalMinutes is not { } minutes)
        {
            return late;
        }
        var interval = TimeSpan.FromMinutes(minutes);
        foreach (var nap in report.Where(e => e.Kind == ReportEntryKind.Nap && e.StartedAtUtc is not null))
        {
            var previous = nap.StartedAtUtc!.Value;
            foreach (var check in ChecksIn(report, previous, nap.EndedAtUtc))
            {
                if (check.OccurredAtUtc - previous > interval)
                {
                    late.Add(check.Id);
                }
                previous = check.OccurredAtUtc;
            }
        }
        return late;
    }

    /// <summary>
    /// The gaps in a report's sleep checks (Milestone 3.6, task 1): in each nap started by
    /// <paramref name="nowUtc"/>, every stretch longer than the interval from the child falling
    /// asleep or a check to the next check or waking. A nap not ended is open to now, so one still
    /// unchecked past the interval is a gap with no end. None when the room has no interval.
    /// <paramref name="report"/> is the report as it stands (<see cref="DailyReport.Current"/>).
    /// </summary>
    public static IReadOnlyList<SleepCheckGap> Gaps(IReadOnlyList<ReportEntryRecord> report, int? intervalMinutes, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(report);
        var gaps = new List<SleepCheckGap>();
        if (intervalMinutes is not { } minutes)
        {
            return gaps;
        }
        var interval = TimeSpan.FromMinutes(minutes);
        var naps = report
            .Where(e => e.Kind == ReportEntryKind.Nap && e.StartedAtUtc is { } started && started <= nowUtc)
            .OrderBy(e => e.StartedAtUtc);
        foreach (var nap in naps)
        {
            var previous = nap.StartedAtUtc!.Value;
            foreach (var check in ChecksIn(report, previous, nap.EndedAtUtc ?? nowUtc))
            {
                if (check.OccurredAtUtc - previous > interval)
                {
                    gaps.Add(new SleepCheckGap(nap, previous, check.OccurredAtUtc));
                }
                previous = check.OccurredAtUtc;
            }
            if (nap.EndedAtUtc is { } ended)
            {
                if (ended - previous > interval)
                {
                    gaps.Add(new SleepCheckGap(nap, previous, ended));
                }
            }
            else if (nowUtc - previous > interval)
            {
                gaps.Add(new SleepCheckGap(nap, previous, null));
            }
        }
        return gaps;
    }

    private static IEnumerable<ReportEntryRecord> ChecksIn(IEnumerable<ReportEntryRecord> report, DateTimeOffset from, DateTimeOffset? until) =>
        report
            .Where(e => e.Kind == ReportEntryKind.SleepCheck && e.OccurredAtUtc >= from && (until is null || e.OccurredAtUtc <= until))
            .OrderBy(e => e.OccurredAtUtc);
}
