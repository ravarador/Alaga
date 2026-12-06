using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>Where a time off request stands (Milestone 3.4, task 5).</summary>
public enum TimeOffState
{
    Requested,

    Approved,

    Declined,
}

/// <summary>
/// A staff member's request for days off (Milestone 3.4, task 5), made on a classroom tablet they
/// unlocked with their PIN, from one day to another (local days at the centre). The centre's
/// managers approve or decline it once; approved time off shows on the schedule, and a shift on it
/// is a gap. Its id is made where the request is sent, so sending it twice records it once. The
/// database refuses deleting a request and changing one already decided.
/// </summary>
public class TimeOffRequest : ITenantOwned
{
    public const int MaxNameLength = 200;

    public const int MaxNoteLength = 500;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid StaffMemberId { get; set; }

    public DateOnly FirstDay { get; set; }

    public DateOnly LastDay { get; set; }

    /// <summary>What the staff member wrote, if anything ("Family wedding").</summary>
    public string? Note { get; set; }

    public DateTimeOffset RequestedAtUtc { get; set; }

    public required string RequestedByName { get; set; }

    /// <summary>The tablet it was asked on.</summary>
    public Guid? TabletId { get; set; }

    public TimeOffState State { get; set; }

    public DateTimeOffset? DecidedAtUtc { get; set; }

    public string? DecidedByName { get; set; }
}
