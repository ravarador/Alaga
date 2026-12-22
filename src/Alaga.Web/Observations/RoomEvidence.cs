using Alaga.Data.Entities;
using Alaga.Shared.Observations;

namespace Alaga.Web.Observations;

/// <summary>A room the person can open the evidence report for.</summary>
public sealed record EvidenceRoomChoice(Guid Id, string Name, string CentreName);

/// <summary>One child of the room in the evidence report: how many observations of them this month.</summary>
public sealed record EvidenceChild(Guid Id, string Name, int Observations);

/// <summary>One foundation or goal in the evidence report: how many of the month's observations show it.</summary>
public sealed record EvidenceFoundation(LearningFoundation Foundation, string Name, int Observations);

/// <summary>
/// A room's evidence report for a month (Milestone 3.1, task 4): how many observations of the
/// room's children each foundation has, and the children with none, so the educators see where
/// the room's documentation is thin. The foundations, or goals, are the ones of the centre's
/// <paramref name="Province"/>.
/// </summary>
public sealed record RoomEvidenceReport(
    Guid RoomId, string RoomName, string CentreName, string Province, DateOnly Month, DateOnly Today, int Total,
    IReadOnlyList<EvidenceFoundation> Foundations, IReadOnlyList<EvidenceChild> Children)
{
    /// <summary>The room's children with no observation this month, by name.</summary>
    public IReadOnlyList<EvidenceChild> WithNone => Children.Where(c => c.Observations == 0).ToList();
}

/// <summary>An observation as the evidence report counts it: its day, foundations and children.</summary>
public sealed record EvidenceObservation(DateOnly ObservedOn, LearningFoundation Foundations, IReadOnlyCollection<Guid> ChildIds);

/// <summary>
/// How the evidence report counts (Milestone 3.1, task 4). An observation counts once for the
/// room, and once for each foundation it shows, when it is of at least one of the room's children
/// and seen in the month; each child counts the observations they are in.
/// </summary>
public static class RoomEvidence
{
    /// <summary>The first day of the month <paramref name="day"/> is in.</summary>
    public static DateOnly MonthOf(DateOnly day) => new(day.Year, day.Month, 1);

    public static (int Total, IReadOnlyList<EvidenceFoundation> Foundations, IReadOnlyList<EvidenceChild> Children) Count(
        DateOnly month, IReadOnlyList<(Guid Id, string Name)> children, IEnumerable<EvidenceObservation> observations, string province)
    {
        ArgumentNullException.ThrowIfNull(children);
        ArgumentNullException.ThrowIfNull(observations);
        var first = MonthOf(month);
        var next = first.AddMonths(1);
        var roomIds = children.Select(c => c.Id).ToHashSet();
        var counted = observations
            .Where(o => o.ObservedOn >= first && o.ObservedOn < next && o.ChildIds.Any(roomIds.Contains))
            .ToList();
        var foundations = ObservationRules.For(province)
            .Select(f => new EvidenceFoundation(f, ObservationRules.Describe(f), counted.Count(o => o.Foundations.HasFlag(f))))
            .ToList();
        var perChild = children
            .Select(c => new EvidenceChild(c.Id, c.Name, counted.Count(o => o.ChildIds.Contains(c.Id))))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return (counted.Count, foundations, perChild);
    }
}
