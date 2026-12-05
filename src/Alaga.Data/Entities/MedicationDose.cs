using Alaga.Data.Tenancy;
using Alaga.Ratios;

namespace Alaga.Data.Entities;

/// <summary>
/// One dose of a medication given to a child (Milestone 1.6, task 5), against the guardian's
/// authorization, which says the medication and the amount (O. Reg. 137/15, s. 40(1)(d)). Logged on
/// the classroom tablet; the family sees it on their page. Append-only: a dose is never changed or
/// deleted, which a trigger enforces. The device makes the id, so sending twice is safe.
/// </summary>
public class MedicationDose : ITenantOwned
{
    public const int MaxNameLength = 200;

    /// <summary>Made on the device that logged it.</summary>
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid ChildId { get; set; }

    public Guid AuthorizationId { get; set; }

    /// <summary>When it was given, in UTC.</summary>
    public DateTimeOffset GivenAtUtc { get; set; }

    public string? Note { get; set; }

    /// <summary>When the server stored it.</summary>
    public DateTimeOffset RecordedAtUtc { get; set; }

    /// <summary>The account signed in when it was logged. No foreign key: the dose outlives the account.</summary>
    public Guid? RecordedByUserId { get; set; }

    /// <summary>The classroom tablet it was logged on, if any.</summary>
    public Guid? TabletId { get; set; }

    /// <summary>On a tablet, the staff member who unlocked it with their PIN.</summary>
    public Guid? RecordedByStaffMemberId { get; set; }

    /// <summary>Who gave it, kept as it was.</summary>
    public required string RecordedByName { get; set; }

    public MedicationDoseRecord ToRecord() => new(Id, ChildId, AuthorizationId, GivenAtUtc, Note, RecordedByName);
}
