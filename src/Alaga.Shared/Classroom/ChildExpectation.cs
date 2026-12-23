using Alaga.Ratios;
using Alaga.Ratios.Localization;

namespace Alaga.Shared.Classroom;

/// <summary>
/// What is expected of a child now, from where they are, their usual visits of the day and what their
/// family said (gaps in the plan, task 2). Worked out the same way on the tablet and in the office, by
/// <see cref="AttendanceNoticeRules"/>.
/// </summary>
/// <param name="Status">Where the child is, or null for one who hasn't come today.</param>
/// <param name="Said">What the family said about today that is worth showing: once the child is here, only who picks them up.</param>
/// <param name="DueAt">For a child who isn't here, about when they come. Null when nobody knows, and when they aren't to come any more today.</param>
/// <param name="LeavesAt">For a child who is here, about when they are picked up.</param>
/// <param name="IsSaid">Whether the family said that time; otherwise it is the usual one.</param>
/// <param name="ShouldAsk">Whether staff should find out now why the child isn't here, or still is.</param>
/// <param name="CanFollowUp">Whether there is anything for staff to find out.</param>
/// <param name="IsNotDueToday">Whether the child doesn't usually come today.</param>
public sealed record ChildExpectation(
    ChildStatus? Status, IReadOnlyList<AttendanceNoticeRecord> Said, bool IsAway, TimeOnly? DueAt, TimeOnly? LeavesAt, bool IsSaid, bool ShouldAsk,
    bool CanFollowUp, bool IsNotDueToday)
{
    public static ChildExpectation Of(ClassroomState state, ClassroomChild child, ChildPresence? presence, TimeOnly now)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(child);
        var said = state.Day.NoticesOf(child.Id);
        var visits = child.Usual ?? [];
        // What was said before the child came or left is out of date, unless staff marked them absent.
        var since = presence is null ? said : said.Since(presence.SinceUtc, state.LocalTime(presence.SinceUtc));
        switch (presence?.Status)
        {
            case ChildStatus.Present:
                var leaves = AttendanceNoticeRules.LeavesAt(said, visits);
                var isLate = AttendanceNoticeRules.ShouldAsk(leaves, since.LastTriedAt, now);
                return new(ChildStatus.Present, [.. said.Pickups, .. since.NoAnswers], false, null, leaves, said.PickedUpAt is not null, isLate, isLate, false);
            case ChildStatus.CheckedOut:
                var back = AttendanceNoticeRules.DueAt(since, visits, now, state.LocalTime(presence.SinceUtc));
                return new(
                    ChildStatus.CheckedOut, back is null ? [] : [.. said.All.Except(said.NoAnswers), .. since.NoAnswers], false, back, null, since.ComesAt is not null,
                    AttendanceNoticeRules.ShouldAsk(back, since.LastTriedAt, now), back is not null, false);
            case ChildStatus.Absent:
                // Marked absent by staff, whatever was said before; the family can still say the child comes after all.
                var comes = since.ComesAt;
                return new(
                    ChildStatus.Absent, said.All, comes is null, comes, null, comes is not null, AttendanceNoticeRules.ShouldAsk(comes, since.LastTriedAt, now),
                    !said.IsAway, false);
            default:
                var due = AttendanceNoticeRules.DueAt(said, visits, now);
                var isNotDue = child.IsNotDueToday && said.Arrival is null;
                return new(
                    null, said.All, said.IsAway, due, null, said.ComesAt is not null, AttendanceNoticeRules.ShouldAsk(due, said.LastTriedAt, now),
                    !said.IsAway && !isNotDue, isNotDue);
        }
    }

    /// <summary>What the time means for staff, or null when there is nothing to add to where the child is and what was said.</summary>
    public string? Text => this switch
    {
        { Status: ChildStatus.Present, ShouldAsk: true, LeavesAt: { } leaves } => IsSaid
            ? Words.Of("Still here: should have been picked up at about {0}", Time(leaves))
            : Words.Of("Still here: usually picked up by {0}", Time(leaves)),
        { Status: ChildStatus.Present } => null,
        { ShouldAsk: true, DueAt: { } due } => IsSaid
            ? Words.Of("Not here yet: should have come at about {0}", Time(due))
            : Words.Of("No word yet: usually comes at {0}", Time(due)),
        { IsSaid: true } => null,
        { Status: ChildStatus.CheckedOut, DueAt: { } back } => Words.Of("Usually back at {0}", Time(back)),
        { DueAt: { } due } => Words.Of("Usually comes at {0}", Time(due)),
        { IsNotDueToday: true } => Words.Of("Doesn't usually come today"),
        _ => null,
    };

    private static string Time(TimeOnly time) => Dates.Format(time, "h:mm tt");
}
