namespace Alaga.Ratios;

/// <summary>
/// What an attendance event records (Milestone 1.2, task 3; docs/design/phase-1-spike.md,
/// section 2). Events are never edited: a mistake is put right with an <see cref="Undone"/> event.
/// Stored by name.
/// </summary>
public enum AttendanceKind
{
    /// <summary>A child arrives and goes to a room.</summary>
    ChildCheckedIn,

    /// <summary>A child leaves: for the day, or for school (<see cref="LeavingFor"/>).</summary>
    ChildCheckedOut,

    /// <summary>A child is marked absent for the day, with a reason if one is given.</summary>
    ChildAbsent,

    /// <summary>A child moves to another room.</summary>
    ChildMoved,

    /// <summary>A staff member signs in to a room. Signing in to another room moves them there.</summary>
    StaffSignedIn,

    /// <summary>A staff member signs out of their room.</summary>
    StaffSignedOut,

    /// <summary>Takes back an earlier event entered by mistake.</summary>
    Undone,
}

/// <summary>
/// Where a child goes who leaves without anyone from their pickup list, as their parent allowed
/// (Alberta plan, task 18). Stored by name.
/// </summary>
public enum LeavingFor
{
    /// <summary>To school: on the school bus, on foot, or with the centre's staff.</summary>
    School,

    /// <summary>On their own, home or wherever their parent said.</summary>
    Home,
}

/// <summary>One stored attendance event, as the replay needs it.</summary>
/// <param name="OccurredAtUtc">When it happened, by the device's clock.</param>
/// <param name="ReceivedAtUtc">When the server stored it: breaks ties between events with the same time.</param>
/// <param name="LeftFor">For a check-out with nobody from the pickup list, where the child went.</param>
/// <param name="ByParent">The name of the guardian who checked the child in or out themselves, at the door (<see cref="DoorCodes"/>).</param>
public sealed record AttendanceRecord(
    Guid Id, AttendanceKind Kind, DateTimeOffset OccurredAtUtc, DateTimeOffset ReceivedAtUtc,
    Guid? ChildId = null, Guid? StaffMemberId = null, Guid? RoomId = null, Guid? UndoesEventId = null, LeavingFor? LeftFor = null,
    string? ByParent = null);

public enum ChildStatus
{
    /// <summary>Checked in, and in <see cref="ChildPresence.RoomId"/>.</summary>
    Present,

    /// <summary>Checked out: gone for the day, or to school (<see cref="ChildPresence.LeftFor"/>).</summary>
    CheckedOut,

    /// <summary>Marked absent.</summary>
    Absent,
}

/// <summary>Where a child is, and since when.</summary>
/// <param name="LeftFor">For a child checked out with nobody from their pickup list, where they went.</param>
/// <param name="ByParent">The name of the guardian who said so themselves at the door, if one did.</param>
public sealed record ChildPresence(ChildStatus Status, Guid? RoomId, DateTimeOffset SinceUtc, LeavingFor? LeftFor = null, string? ByParent = null);

/// <summary>The room a staff member is signed in to, and since when.</summary>
public sealed record StaffPresence(Guid RoomId, DateTimeOffset SinceUtc);

/// <summary>
/// Who is where, worked out from a day's events. A child with no events hasn't arrived yet and
/// isn't listed; nor is a staff member who isn't signed in to a room.
/// </summary>
public sealed record Presence(
    IReadOnlyDictionary<Guid, ChildPresence> Children,
    IReadOnlyDictionary<Guid, StaffPresence> Staff)
{
    public IEnumerable<Guid> ChildrenIn(Guid roomId) =>
        Children.Where(c => c.Value.Status == ChildStatus.Present && c.Value.RoomId == roomId).Select(c => c.Key);

    public IEnumerable<Guid> StaffIn(Guid roomId) => Staff.Where(s => s.Value.RoomId == roomId).Select(s => s.Key);
}

/// <summary>
/// Replays attendance events into who is where (Milestone 1.2, task 3). Plain code with no
/// database, so the tablet app can replay its own events offline (phase-1 spike, section 3).
/// Events are taken in the order they happened, by the device's clock, so an event sent late
/// from an offline tablet still lands in its place. The replay is lenient: an event that
/// doesn't follow from the last one, such as a check-out with no check-in, still applies, because
/// the event is what someone saw.
/// </summary>
public static class AttendanceReplay
{
    public static Presence Replay(IEnumerable<AttendanceRecord> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var list = events.ToList();

        // An undo takes back the event it names, wherever it falls in the day. An undo can't be undone.
        var undone = list
            .Where(e => e.Kind == AttendanceKind.Undone && e.UndoesEventId is not null)
            .Select(e => e.UndoesEventId!.Value)
            .ToHashSet();

        var children = new Dictionary<Guid, ChildPresence>();
        var staff = new Dictionary<Guid, StaffPresence>();
        var ordered = list
            .Where(e => e.Kind != AttendanceKind.Undone && !undone.Contains(e.Id))
            .OrderBy(e => e.OccurredAtUtc)
            .ThenBy(e => e.ReceivedAtUtc)
            .ThenBy(e => e.Id);

        foreach (var e in ordered)
        {
            switch (e.Kind)
            {
                case AttendanceKind.ChildCheckedIn or AttendanceKind.ChildMoved when e is { ChildId: { } child, RoomId: { } room }:
                    children[child] = new ChildPresence(ChildStatus.Present, room, e.OccurredAtUtc, ByParent: e.ByParent);
                    break;
                case AttendanceKind.ChildCheckedOut when e.ChildId is { } child:
                    children[child] = new ChildPresence(ChildStatus.CheckedOut, null, e.OccurredAtUtc, e.LeftFor, e.ByParent);
                    break;
                case AttendanceKind.ChildAbsent when e.ChildId is { } child:
                    children[child] = new ChildPresence(ChildStatus.Absent, null, e.OccurredAtUtc);
                    break;
                case AttendanceKind.StaffSignedIn when e is { StaffMemberId: { } member, RoomId: { } room }:
                    staff[member] = new StaffPresence(room, e.OccurredAtUtc);
                    break;
                case AttendanceKind.StaffSignedOut when e.StaffMemberId is { } member:
                    staff.Remove(member);
                    break;
            }
        }

        return new Presence(children, staff);
    }
}
