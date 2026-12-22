using Alaga.Ratios;
using Alaga.Web.Schedule;

namespace Alaga.Web.Claims;

/// <summary>
/// One time a child was at the centre, on the day it began. With a check-in or a check-out missing it
/// counts for nothing: Alaga never guesses a time.
/// </summary>
/// <param name="IsStillHere">Checked in and not out yet, which is not a mistake.</param>
public sealed record ChildStay(Guid ChildId, DateOnly Day, DateTimeOffset? InUtc, DateTimeOffset? OutUtc, bool IsStillHere = false)
{
    public int Minutes => InUtc is { } arrived && OutUtc is { } left ? Math.Max(0, (int)Math.Floor((left - arrived).TotalMinutes)) : 0;
}

/// <summary>A staff member signed in to a room, until they signed out or went to another. No end when they never signed out.</summary>
public sealed record RoomStretch(Guid StaffId, DateTimeOffset FromUtc, DateTimeOffset? ToUtc);

/// <summary>
/// What a period's attendance says for the monthly claim (Alberta plan, task 11): each time a child was
/// at the centre, the days they were marked absent, the room they were checked in to most often, and when
/// each staff member was in a room.
/// </summary>
public sealed record ClaimAttendance(
    IReadOnlyList<ChildStay> Stays, IReadOnlySet<(Guid ChildId, DateOnly Day)> Absences, IReadOnlyDictionary<Guid, Guid> MainRooms,
    IReadOnlyList<RoomStretch> InRooms)
{
    /// <summary>
    /// Pairs each check-in with the check-out after it, by the same rules as <see cref="AttendanceReplay"/>:
    /// undone events don't count, and events are taken in the order they happened.
    /// </summary>
    /// <param name="overnight">A 24-hour centre, where a child or an educator can still be there after midnight.</param>
    public static ClaimAttendance Read(IEnumerable<AttendanceRecord> events, TimeZoneInfo zone, bool overnight, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(events);
        var list = events.ToList();
        var undone = list.Where(e => e.Kind == AttendanceKind.Undone && e.UndoesEventId is not null).Select(e => e.UndoesEventId!.Value).ToHashSet();
        var stays = new List<ChildStay>();
        var absences = new HashSet<(Guid, DateOnly)>();
        var checkIns = new List<(Guid Child, Guid Room)>();
        var inRooms = new List<RoomStretch>();
        var present = new Dictionary<Guid, DateTimeOffset>();
        var signedIn = new Dictionary<Guid, DateTimeOffset>();
        DateOnly DayOf(DateTimeOffset at) => TimesheetRules.LocalDay(at, zone);
        bool SameVisit(DateTimeOffset from, DateTimeOffset to) => overnight || DayOf(from) == DayOf(to);

        foreach (var e in list.Where(e => e.Kind != AttendanceKind.Undone && !undone.Contains(e.Id))
            .OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.ReceivedAtUtc).ThenBy(e => e.Id))
        {
            var at = e.OccurredAtUtc;
            switch (e.Kind)
            {
                case AttendanceKind.ChildCheckedIn or AttendanceKind.ChildMoved when e is { ChildId: { } child, RoomId: { } room }:
                    if (e.Kind == AttendanceKind.ChildCheckedIn)
                    {
                        checkIns.Add((child, room));
                    }
                    if (present.TryGetValue(child, out var since))
                    {
                        // A move keeps the visit going. A check-in on another day starts a new one: nobody
                        // checked them out of the last.
                        if (DayOf(since) == DayOf(at) || (overnight && e.Kind == AttendanceKind.ChildMoved))
                        {
                            break;
                        }
                        stays.Add(new ChildStay(child, DayOf(since), since, null));
                    }
                    present[child] = at;
                    break;
                case AttendanceKind.ChildCheckedOut when e.ChildId is { } child:
                    if (present.Remove(child, out var arrived))
                    {
                        if (SameVisit(arrived, at))
                        {
                            stays.Add(new ChildStay(child, DayOf(arrived), arrived, at));
                            break;
                        }
                        stays.Add(new ChildStay(child, DayOf(arrived), arrived, null));
                    }
                    // A second check-out the same day says nothing new.
                    if (!stays.Any(s => s.ChildId == child && s.Day == DayOf(at)))
                    {
                        stays.Add(new ChildStay(child, DayOf(at), null, at));
                    }
                    break;
                case AttendanceKind.ChildAbsent when e.ChildId is { } child:
                    absences.Add((child, DayOf(at)));
                    if (present.Remove(child, out var before))
                    {
                        stays.Add(new ChildStay(child, DayOf(before), before, null));
                    }
                    break;
                case AttendanceKind.StaffSignedIn or AttendanceKind.StaffSignedOut when e.StaffMemberId is { } member:
                    if (signedIn.Remove(member, out var from))
                    {
                        inRooms.Add(new RoomStretch(member, from, SameVisit(from, at) ? at : null));
                    }
                    if (e.Kind == AttendanceKind.StaffSignedIn)
                    {
                        signedIn[member] = at;
                    }
                    break;
            }
        }
        foreach (var (child, since) in present)
        {
            var stillHere = DayOf(since) == DayOf(now) || (overnight && now - since < TimeSpan.FromDays(1));
            stays.Add(new ChildStay(child, DayOf(since), since, null, stillHere));
        }
        inRooms.AddRange(signedIn.Select(s => new RoomStretch(s.Key, s.Value, null)));
        var mainRooms = checkIns.GroupBy(c => c.Child)
            .ToDictionary(g => g.Key, g => g.GroupBy(c => c.Room).OrderByDescending(r => r.Count()).First().Key);
        return new ClaimAttendance(stays, absences, mainRooms, inRooms);
    }

    /// <summary>The days at least one child was at the centre.</summary>
    public IReadOnlySet<DateOnly> DaysWithChildren(TimeZoneInfo zone) =>
        Stays.SelectMany(s => s.OutUtc is { } left ? new[] { s.Day, TimesheetRules.LocalDay(left, zone) } : [s.Day]).ToHashSet();
}
