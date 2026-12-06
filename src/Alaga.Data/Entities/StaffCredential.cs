using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>A staff credential the centre keeps on file (Milestone 3.3, task 1). Stored by name.</summary>
public enum StaffCredentialKind
{
    /// <summary>
    /// Registration with the College of Early Childhood Educators: a registered early childhood
    /// educator is qualified while a member in good standing (O. Reg. 137/15, s. 54(1)).
    /// </summary>
    EceRegistration,

    /// <summary>
    /// Standard first aid, including infant and child CPR, from a training agency the WSIB
    /// recognizes (O. Reg. 137/15, s. 58(2)).
    /// </summary>
    FirstAid,

    /// <summary>A police vulnerable sector check (O. Reg. 137/15, ss. 60 and 62(1)(a)).</summary>
    VulnerableSectorCheck,

    /// <summary>A signed offence declaration, in the years between checks (O. Reg. 137/15, ss. 59(1) and 62(1)(b)).</summary>
    OffenceDeclaration,
}

/// <summary>
/// One credential of a staff member, as the centre recorded it (Milestone 3.3, task 1): its kind,
/// the day on it (registered or renewed, certified, the check's date, or the declaration signed),
/// a reference such as a registration or certificate number, and, for a registration or a first aid
/// certificate, the day it expires or is due for renewal. A check's and a declaration's due days
/// follow from O. Reg. 137/15, s. 62, so they are worked out, not stored. Rows are never changed or
/// deleted: a renewal is a new row, and the latest of each kind stands.
/// </summary>
public class StaffCredential : ITenantOwned
{
    public const int MaxReferenceLength = 100;

    public const int MaxNoteLength = 500;

    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid StaffMemberId { get; set; }

    public StaffCredentialKind Kind { get; set; }

    /// <summary>The day on the credential, local to the centre.</summary>
    public DateOnly IssuedOn { get; set; }

    /// <summary>For a registration or a first aid certificate: the day it expires or is due for renewal. Null for the others.</summary>
    public DateOnly? ExpiresOn { get; set; }

    /// <summary>A registration, certificate or check number.</summary>
    public string? Reference { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public string RecordedByName { get; set; } = "";
}
