using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Ratios.Localization;

namespace Alaga.Shared.Classroom;

/// <summary>
/// A room's ratio and a centre's attendance in words, the same on the classroom tablet and on the
/// office's attendance page.
/// </summary>
public static class RatioWords
{
    /// <summary>
    /// The rule a room goes by now: "Toddler ratio 1:5, groups of up to 15", or its reduced or rest
    /// ratio and until when.
    /// </summary>
    public static string Rule(RoomVerdict verdict, GuardRules rules)
    {
        ArgumentNullException.ThrowIfNull(verdict);
        ArgumentNullException.ThrowIfNull(rules);
        var rule = rules.For(verdict.RuleApplied);
        var group = AgeGroupNames.Describe(verdict.RuleApplied);
        // "Toddler ratio 1:5", but "3 to under 4 years: ratio 1:8": see GoesBeforeANoun.
        var beforeRatio = AgeGroupNames.GoesBeforeANoun(verdict.RuleApplied);
        if (verdict.IsReduced && rules.ReducedRatios == ReducedRatios.RestOnly)
        {
            return Capitalised(verdict.ReducedUntil is { } restEnds
                ? Words.Of("{0}: rest ratio {1}:{2} until {3}, groups of up to {4}", group, rule.ReducedStaff, rule.ReducedChildren, Dates.Format(restEnds, "h:mm tt"), verdict.MaxGroupSize)
                : Words.Of("{0}: rest ratio {1}:{2} while every child is asleep, groups of up to {3}", group, rule.ReducedStaff, rule.ReducedChildren, verdict.MaxGroupSize));
        }
        if (verdict.IsReduced && verdict.ReducedUntil is { } until)
        {
            return Capitalised(beforeRatio
                ? Words.Of("Reduced {0} ratio {1}:{2} until {3}, groups of up to {4}", group, rule.ReducedStaff, rule.ReducedChildren, Dates.Format(until, "h:mm tt"), verdict.MaxGroupSize)
                : Words.Of("{0}: reduced ratio {1}:{2} until {3}, groups of up to {4}", group, rule.ReducedStaff, rule.ReducedChildren, Dates.Format(until, "h:mm tt"), verdict.MaxGroupSize));
        }
        return Capitalised(verdict.MaxGroupSize is null
            ? Words.Of("{0}: ratio {1}:{2}", group, rule.Staff, rule.Children)
            : beforeRatio
                ? Words.Of("{0} ratio {1}:{2}, groups of up to {3}", group, rule.Staff, rule.Children, verdict.MaxGroupSize)
                : Words.Of("{0}: ratio {1}:{2}, groups of up to {3}", group, rule.Staff, rule.Children, verdict.MaxGroupSize));
    }

    /// <summary>What happened, in one line: "Elsie Novak checked in to Foxes". An undo has no words of its own.</summary>
    /// <param name="byParent">The guardian who checked the child in or out themselves at the door, if one did.</param>
    public static string? Event(AttendanceKind kind, string? who, string? room, LeavingFor? leftFor = null, string? byParent = null) => kind switch
    {
        AttendanceKind.ChildCheckedIn when byParent is not null => Words.Of("{0} checked in to {1} by {2}", who, room, byParent),
        AttendanceKind.ChildCheckedOut when byParent is not null => Words.Of("{0} checked out by {1}", who, byParent),
        AttendanceKind.ChildCheckedIn => Words.Of("{0} checked in to {1}", who, room),
        AttendanceKind.ChildAbsent => Words.Of("{0} marked absent", who),
        AttendanceKind.ChildMoved => Words.Of("{0} moved to {1}", who, room),
        AttendanceKind.ChildCheckedOut when leftFor == LeavingFor.School => Words.Of("{0} left for school", who),
        AttendanceKind.ChildCheckedOut when leftFor == LeavingFor.Home => Words.Of("{0} left on their own", who),
        AttendanceKind.ChildCheckedOut => Words.Of("{0} checked out", who),
        AttendanceKind.StaffSignedIn => Words.Of("{0} signed in to {1}", who, room),
        AttendanceKind.StaffSignedOut => Words.Of("{0} signed out", who),
        _ => null,
    };

    private static string Capitalised(string words) => char.ToUpperInvariant(words[0]) + words[1..];
}
