using Alaga.Data.Tenancy;
using Alaga.Ratios;

namespace Alaga.Data.Entities;

/// <summary>
/// An incident report about one child (Milestone 1.6, task 1): when and where it happened, what
/// happened, any injury and the first aid given, and who at the centre was told. An educator logs
/// it on the classroom tablet; it is kept on the child's record, where a director can correct it
/// until the family signs (task 2). Every change is in the audit log, so the report's history is
/// kept. The device makes the id, so sending twice is safe.
/// </summary>
public class Incident : ITenantOwned
{
    public const int MaxNameLength = 200;

    /// <summary>Made on the device that logged it.</summary>
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid ChildId { get; set; }

    /// <summary>When it happened, in UTC.</summary>
    public DateTimeOffset OccurredAtUtc { get; set; }

    public required string Location { get; set; }

    public required string WhatHappened { get; set; }

    /// <summary>Any injury, or null when there was none.</summary>
    public string? Injury { get; set; }

    /// <summary>The first aid given, or null when there was no injury.</summary>
    public string? FirstAid { get; set; }

    /// <summary>Who at the centre was told, if anyone yet.</summary>
    public string? WhoWasTold { get; set; }

    /// <summary>When the server stored it.</summary>
    public DateTimeOffset RecordedAtUtc { get; set; }

    /// <summary>The account signed in when it was logged. No foreign key: the report outlives the account.</summary>
    public Guid? RecordedByUserId { get; set; }

    /// <summary>The classroom tablet it was logged on, if any.</summary>
    public Guid? TabletId { get; set; }

    /// <summary>On a tablet, the staff member who unlocked it with their PIN.</summary>
    public Guid? RecordedByStaffMemberId { get; set; }

    /// <summary>Who logged it, kept as it was.</summary>
    public required string RecordedByName { get; set; }

    /// <summary>When a director last corrected it, if ever.</summary>
    public DateTimeOffset? CorrectedAtUtc { get; set; }

    /// <summary>Who last corrected it, kept as it was.</summary>
    public string? CorrectedByName { get; set; }

    /// <summary>When the child's guardians were emailed about it (task 2), once tried.</summary>
    public DateTimeOffset? FamilyEmailedAtUtc { get; set; }

    /// <summary>How many guardians it was emailed to: none when no guardian has an email address.</summary>
    public int? FamilyEmailCount { get; set; }

    /// <summary>When a guardian signed it (task 2). Once signed, the report is never changed, which the database enforces.</summary>
    public DateTimeOffset? SignedAtUtc { get; set; }

    /// <summary>The name the guardian typed to sign, kept as typed.</summary>
    public string? SignedByName { get; set; }

    /// <summary>The guardian's contact record. No foreign key: the signature outlives the contact.</summary>
    public Guid? SignedByContactId { get; set; }

    /// <summary>The guardian's account. No foreign key: the signature outlives the account.</summary>
    public Guid? SignedByUserId { get; set; }

    public IncidentRecord ToRecord() =>
        new(Id, ChildId, OccurredAtUtc, Location, WhatHappened, Injury, FirstAid, WhoWasTold, RecordedByName);
}
