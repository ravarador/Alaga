using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// An emergency roll call at a centre (Milestone 3.5, task 3): who started it, when and why. The
/// people present when it started are its <see cref="EmergencyRollCallEntry"/> rows. A past event,
/// so the times are UTC. It ends once, when everyone is accounted for or the director ends it.
/// </summary>
public class EmergencyRollCall : ITenantOwned
{
    public const int MaxReasonLength = 200;

    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public required string Reason { get; set; }

    public DateTimeOffset StartedAtUtc { get; set; }

    public required string StartedByName { get; set; }

    public DateTimeOffset? EndedAtUtc { get; set; }

    public string? EndedByName { get; set; }
}

/// <summary>Who a roll call entry is.</summary>
public enum RollCallPersonKind
{
    Child,
    Staff,
}

/// <summary>
/// One person present when a roll call started (Milestone 3.5, task 3): a child checked in, or a
/// staff member on the clock or signed in to a room, with the room they were in (none for staff
/// not in a room) and their name as it was then. Marked accounted for once; never deleted.
/// </summary>
public class EmergencyRollCallEntry : ITenantOwned
{
    /// <summary>A child's first and last names (100 each) with a space, or a staff member's name.</summary>
    public const int MaxPersonNameLength = 201;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid RollCallId { get; set; }

    public RollCallPersonKind Kind { get; set; }

    /// <summary>The child's or staff member's id.</summary>
    public Guid PersonId { get; set; }

    public required string Name { get; set; }

    public Guid? RoomId { get; set; }

    /// <summary>The room's name as it was then; null for staff not in a room.</summary>
    public string? RoomName { get; set; }

    public DateTimeOffset? AccountedAtUtc { get; set; }

    public string? AccountedByName { get; set; }
}
