using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A staff member's planned shift on a day (Milestone 3.4, task 2): in a room, or in none (the
/// cook, the office), from a local start time to a local end time, with an unpaid break. Times are
/// local to the centre's time zone, as they are future times. A shift can be changed or removed
/// until its day; every change is in the audit log.
/// </summary>
public class StaffShift : ITenantOwned
{
    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid StaffMemberId { get; set; }

    /// <summary>The room they work in, or null for none (they don't count toward a room's ratio).</summary>
    public Guid? RoomId { get; set; }

    /// <summary>The day, local to the centre.</summary>
    public DateOnly Day { get; set; }

    public TimeOnly StartsAt { get; set; }

    public TimeOnly EndsAt { get; set; }

    /// <summary>The unpaid break, in minutes, taken off the shift's hours.</summary>
    public int BreakMinutes { get; set; }

    public DateTimeOffset PlannedAtUtc { get; set; }

    public required string PlannedByName { get; set; }
}
