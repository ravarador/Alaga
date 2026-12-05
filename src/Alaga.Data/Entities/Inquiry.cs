using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>The weekdays a family wants care on.</summary>
[Flags]
public enum CareDays
{
    None = 0,
    Monday = 1,
    Tuesday = 2,
    Wednesday = 4,
    Thursday = 8,
    Friday = 16,
    Weekdays = Monday | Tuesday | Wednesday | Thursday | Friday,
}

/// <summary>
/// A family asking a centre about a place, from the public inquiry form, signed out (Milestone
/// 2.5, task 1). It holds only what the centre needs to contact them and to place the child on its
/// waitlist (task 2). Written as the inquiry form, never by a signed-in person, and audited.
/// </summary>
public class Inquiry : ITenantOwned
{
    public const int MaxNameLength = 100;

    public const int MaxParentNameLength = 200;

    public const int MaxEmailLength = 256;

    public const int MaxPhoneLength = 40;

    public const int MaxNotesLength = 1000;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Centre Centre { get; set; } = null!;

    public required string ChildFirstName { get; set; }

    public required string ChildLastName { get; set; }

    /// <summary>The child's date of birth, or the expected one for a child not born yet.</summary>
    public DateOnly ChildDateOfBirth { get; set; }

    /// <summary>The first day the family wants care, a date at the centre (no time, so no zone).</summary>
    public DateOnly WantedStartDate { get; set; }

    public CareDays Days { get; set; }

    public required string ParentName { get; set; }

    public required string ParentEmail { get; set; }

    public string? ParentPhone { get; set; }

    public string? Notes { get; set; }

    public DateTimeOffset ReceivedAtUtc { get; set; }
}
