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
    /// recognizes (O. Reg. 137/15, s. 58(2)). In Alberta, first aid certification acceptable to the
    /// province's statutory director (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(b)).
    /// </summary>
    FirstAid,

    /// <summary>
    /// A police vulnerable sector check (O. Reg. 137/15, ss. 60 and 62(1)(a)). In Alberta, a criminal
    /// record check with a vulnerable sector search (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(a)).
    /// </summary>
    VulnerableSectorCheck,

    /// <summary>A signed offence declaration, in the years between checks (O. Reg. 137/15, ss. 59(1) and 62(1)(b)). Ontario only.</summary>
    OffenceDeclaration,

    /// <summary>
    /// Alberta: an early childhood educator certificate. The centre keeps evidence of each educator's
    /// (Alta. Reg. 143/2008, Schedule 1, s. 23(1)(c)). The level is on the staff record. Certificates
    /// have no expiry today; the province can set one from March 1, 2027, so it is optional here.
    /// </summary>
    EceCertificate,
}

/// <summary>
/// One credential of a staff member, as the centre recorded it (Milestone 3.3, task 1): its kind,
/// the day on it (registered or renewed, certified, the check's date, or the declaration signed),
/// a reference such as a registration or certificate number, and, for a registration or a first aid
/// certificate, the day it expires or is due for renewal. A check's and a declaration's due days
/// follow from the province's rules (O. Reg. 137/15, s. 62; Alta. Reg. 143/2008, Schedule 1,
/// s. 25(1)(a)), so they are worked out, not stored. Rows are never changed or deleted: a renewal is
/// a new row, and the latest of each kind stands.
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

    /// <summary>
    /// For a registration or a first aid certificate: the day it expires or is due for renewal. For an
    /// early childhood educator certificate, the same if it has one. Null for the others.
    /// </summary>
    public DateOnly? ExpiresOn { get; set; }

    /// <summary>A registration, certificate or check number.</summary>
    public string? Reference { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public string RecordedByName { get; set; } = "";
}
