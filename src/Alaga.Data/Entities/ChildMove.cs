using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A child's move to another centre of the organisation (Milestone 4.3, task 3), on a chosen day,
/// into a room there. Until that day the child stays at the old centre; on it, the child's centre
/// and room change and <see cref="MovedAtUtc"/> is set. The child's record, contacts, health
/// alerts, reports, observations, incidents and documents go with them, as they belong to the
/// child; the old centre keeps its attendance and daily records, which name it. Rows are never
/// deleted, and a move is only made or cancelled once, so the history of where a child has been
/// stays as it was.
/// </summary>
public class ChildMove : ITenantOwned
{
    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid ChildId { get; set; }

    public Child Child { get; set; } = null!;

    /// <summary>The centre the child moves from, as it was when the move was recorded.</summary>
    public Guid FromCentreId { get; set; }

    public Centre FromCentre { get; set; } = null!;

    public Guid ToCentreId { get; set; }

    public Centre ToCentre { get; set; } = null!;

    /// <summary>The room at the new centre the child starts in.</summary>
    public Guid ToRoomId { get; set; }

    public Room ToRoom { get; set; } = null!;

    /// <summary>The first day at the new centre, as a date in its time zone.</summary>
    public DateOnly MovesOn { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }

    /// <summary>When the child's centre and room were changed, once the day came.</summary>
    public DateTimeOffset? MovedAtUtc { get; set; }

    /// <summary>When the move was called off before its day, and by whom.</summary>
    public DateTimeOffset? CancelledAtUtc { get; set; }

    public string? CancelledByName { get; set; }

    public bool IsPending => MovedAtUtc is null && CancelledAtUtc is null;
}
