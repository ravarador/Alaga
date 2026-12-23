using Alaga.Data.Tenancy;
using Alaga.Ratios;

namespace Alaga.Data.Entities;

/// <summary>
/// One thing that happened at a centre's door or in a room: a child checked in, checked out,
/// marked absent or moved, or a staff member signed in to or out of a room (Milestone 1.2, task 3).
/// The device makes the id, so a device that sends an event twice, because it never heard back,
/// can't store it twice (docs/design/phase-1-spike.md, section 2). Events are never changed or
/// deleted, which the database enforces; a mistake is put right with an
/// <see cref="AttendanceKind.Undone"/> event. Who is where is worked out from the events by
/// <see cref="AttendanceReplay"/>.
/// </summary>
public class AttendanceEvent : ITenantOwned
{
    public const int MaxNoteLength = 500;

    /// <summary>Made on the device that recorded the event.</summary>
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public AttendanceKind Kind { get; set; }

    /// <summary>The child, for the child events.</summary>
    public Guid? ChildId { get; set; }

    /// <summary>The staff member, for the staff events.</summary>
    public Guid? StaffMemberId { get; set; }

    /// <summary>The room checked in to, moved to or signed in to.</summary>
    public Guid? RoomId { get; set; }

    /// <summary>The reason for an absence, if one was given.</summary>
    public string? Note { get; set; }

    /// <summary>For an <see cref="AttendanceKind.Undone"/> event, the event it takes back.</summary>
    public Guid? UndoesEventId { get; set; }

    /// <summary>When it happened, by the device's clock, in UTC. A late event keeps its own time.</summary>
    public DateTimeOffset OccurredAtUtc { get; set; }

    /// <summary>When the server stored it.</summary>
    public DateTimeOffset ReceivedAtUtc { get; set; }

    /// <summary>The account signed in when it was recorded. No foreign key: the event outlives the account.</summary>
    public Guid? RecordedByUserId { get; set; }

    /// <summary>
    /// The classroom tablet it was recorded on, if any (Milestone 1.2, task 4); for a parent's own
    /// check-in or check-out, the tablet that showed them the code.
    /// </summary>
    public Guid? TabletId { get; set; }

    /// <summary>On a tablet, the staff member who unlocked it with their PIN.</summary>
    public Guid? RecordedByStaffMemberId { get; set; }

    /// <summary>
    /// The guardian who checked the child in or out on their own phone, at the centre's door (gaps in the
    /// plan, task 3). For a check-out they are also who the child went with.
    /// </summary>
    public Guid? RecordedByContactId { get; set; }

    /// <summary>
    /// For a check-out, the contact the child was released to, who was on the child's pickup list
    /// at the time (Milestone 1.2, task 7).
    /// </summary>
    public Guid? PickedUpByContactId { get; set; }

    /// <summary>
    /// For a check-out, the parent's word that named who the child was released to, when it was someone
    /// for that day only (gaps in the plan, task 2).
    /// </summary>
    public Guid? PickedUpByNoticeId { get; set; }

    /// <summary>
    /// For a check-out with nobody from the pickup list, where the child went, as their parent allowed
    /// at the time (<see cref="LeavingPermission"/>).
    /// </summary>
    public LeavingFor? LeftFor { get; set; }

    /// <param name="byParent">The name of the guardian behind <see cref="RecordedByContactId"/>, where a screen shows it.</param>
    public AttendanceRecord ToRecord(string? byParent = null) =>
        new(Id, Kind, OccurredAtUtc, ReceivedAtUtc, ChildId, StaffMemberId, RoomId, UndoesEventId, LeftFor, byParent);
}
