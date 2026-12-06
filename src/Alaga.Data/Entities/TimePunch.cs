using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>What a time clock punch is (Milestone 3.4, task 4).</summary>
public enum TimePunchKind
{
    ClockIn,

    BreakStart,

    BreakEnd,

    ClockOut,
}

/// <summary>
/// A staff member's punch on the time clock (Milestone 3.4, task 4): clocking in or out, or
/// starting or ending a break, on a registered classroom tablet unlocked with their PIN. Its id is
/// made where the punch is pressed, so sending it twice records it once. A past event, so its time
/// is UTC. Rows are never changed or deleted: the director's corrections (task 6) are kept beside them.
/// </summary>
public class TimePunch : ITenantOwned
{
    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid StaffMemberId { get; set; }

    public TimePunchKind Kind { get; set; }

    public DateTimeOffset AtUtc { get; set; }

    /// <summary>The tablet it was punched on.</summary>
    public Guid? TabletId { get; set; }

    public required string RecordedByName { get; set; }
}
