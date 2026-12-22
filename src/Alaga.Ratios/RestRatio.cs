namespace Alaga.Ratios;

/// <summary>
/// When a room may run at its rest ratio, where rest is the only reason to (Alberta's day care).
/// Alta. Reg. 143/2008, Schedule 1: s. 27(2) gives a second ratio "during all rest periods", and s. 1
/// defines a rest period as any period during which a child is lying down to sleep or rest. There is
/// no lower ratio at arrival or departure, and no limit on how long a rest lasts.
/// <para>
/// The tablet knows two things about rest: the rest period the director set for the room, and the
/// naps educators log. A child who is up isn't resting, so one child up puts the whole room back on
/// its full ratio until they join another group (an interpretation for the director's review, and
/// what a large Alberta operator's policy asks for: docs/design/ratio-spec-alberta.md, A3).
/// </para>
/// </summary>
public static class RestRatio
{
    /// <summary>The longest rest period a room may be set. It catches typing mistakes; it is this app's limit, not a regulation's.</summary>
    public const int MaxRestPeriodMinutes = 240;

    /// <summary>
    /// Whether the rest ratio applies now: through the room's rest period unless a child is known to
    /// be up, and at any other time while every child has a nap logged.
    /// </summary>
    /// <returns>Until when, or null in <c>Until</c> while it lasts only as long as every child is asleep.</returns>
    public static (bool Applies, TimeOnly? Until) Now(GuardRule rule, RestPeriod? restPeriod, TimeOnly now, IReadOnlyList<ChildInRoom> children)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(children);
        if (!rule.MayBeReduced)
        {
            return (false, null);
        }
        if (IsIn(restPeriod, now) && children.All(c => c.IsResting != false))
        {
            return (true, restPeriod!.EndsAt);
        }
        return (children.Count > 0 && children.All(c => c.IsResting == true), null);
    }

    /// <summary>Whether the room's rest period, if it has one, holds this time. Half-open, like Ontario's windows.</summary>
    public static bool IsIn(RestPeriod? restPeriod, TimeOnly now) =>
        restPeriod is not null && now >= restPeriod.StartsAt && now < restPeriod.EndsAt;

    /// <summary>
    /// Whether a child is resting, from their daily report: true during a nap; false after one that
    /// ended since the room's rest period began; null when the report doesn't say. A nap left open
    /// longer than the longest one a report accepts no longer counts: someone forgot to end it.
    /// </summary>
    /// <param name="report">The child's report as it stands (<see cref="DailyReport.Current"/>).</param>
    /// <param name="restSinceUtc">When the room's rest period began today, or null when it has none.</param>
    public static bool? IsResting(IEnumerable<ReportEntryRecord> report, DateTimeOffset atUtc, DateTimeOffset? restSinceUtc)
    {
        ArgumentNullException.ThrowIfNull(report);
        var naps = report.Where(e => e.Kind == ReportEntryKind.Nap && e.StartedAtUtc <= atUtc).ToList();
        if (naps.Any(n => n.EndedAtUtc is { } ended ? ended > atUtc : atUtc - n.StartedAtUtc <= ReportEntryRules.MaxNap))
        {
            return true;
        }
        return restSinceUtc is { } since && naps.Any(n => n.EndedAtUtc >= since) ? false : null;
    }
}
