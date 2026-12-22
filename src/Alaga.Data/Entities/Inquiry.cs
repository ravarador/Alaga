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
/// Why a child goes ahead of earlier inquiries on the waitlist, when the centre's written policy
/// says so (O. Reg. 137/15, s. 75.1(2)(a)): a director sets it.
/// </summary>
public enum WaitlistPriority
{
    None,
    Sibling,
    StaffChild,
    Other,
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

    /// <summary>
    /// The kind of care the family wants, where a province's rules go by program (Alberta plan,
    /// task 6): what they chose on the form, or the only one the centre ran when they asked. It
    /// decides which of the centre's age groups the child waits in. Null in Ontario.
    /// </summary>
    public CareProgram? Program { get; set; }

    public required string ParentName { get; set; }

    public required string ParentEmail { get; set; }

    public string? ParentPhone { get; set; }

    /// <summary>
    /// The language the family used on the form, "en" or "fr" (Milestone 4.4): the centre's emails
    /// to them, such as an offer, are written in it, and an account made for them starts with it.
    /// Null for an inquiry from before languages were kept, read as English.
    /// </summary>
    public string? Language { get; set; }

    public string? Notes { get; set; }

    public DateTimeOffset ReceivedAtUtc { get; set; }

    /// <summary>
    /// The inquiry is the child's place on the centre's waitlist (task 2) until it is closed:
    /// children go by priority, then by when they asked.
    /// </summary>
    public WaitlistPriority Priority { get; set; }

    public const int MaxReasonLength = 200;

    /// <summary>When it left the waitlist, or null while the child waits.</summary>
    public DateTimeOffset? ClosedAtUtc { get; set; }

    public string? ClosedReason { get; set; }

    public string? ClosedByName { get; set; }

    /// <summary>
    /// The SHA-256 of the secret in the family's link to see their child's position (s. 75.1(2)(b)).
    /// Only the hash is kept, as for a tablet's credential. Null for an inquiry made before task 2.
    /// </summary>
    public byte[]? PositionLinkHash { get; set; }
}
