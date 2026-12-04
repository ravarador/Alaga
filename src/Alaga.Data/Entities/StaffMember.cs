using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A person who works at a centre (Milestone 1.1, task 4): what kind of staff they are, which
/// counts toward the ratios, and what qualification they hold, which the ratio guard needs (the
/// ratio specification, R3 and R7). A staff record needn't have a sign-in: a cook or a student
/// on placement may have none. Staff who leave keep their record, with their last day.
/// </summary>
public class StaffMember : ITenantOwned
{
    public const int MaxNameLength = 200;

    public const int MaxPhoneLength = 50;

    public const int MaxEmailLength = 256;

    public const int MaxReferenceLength = 100;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Centre Centre { get; set; } = null!;

    public required string FullName { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public StaffKind Kind { get; set; }

    public StaffQualification Qualification { get; set; }

    /// <summary>
    /// For a registered early childhood educator, their College of Early Childhood Educators
    /// registration number; for an approval, its reference. Kept for the licensing inspection.
    /// </summary>
    public string? QualificationReference { get; set; }

    /// <summary>The first day of work, as a date in the centre's time zone.</summary>
    public DateOnly? StartDate { get; set; }

    /// <summary>The last day of work, once they have left.</summary>
    public DateOnly? EndDate { get; set; }

    /// <summary>
    /// The staff member's tablet PIN, hashed with ASP.NET Core Identity's password hasher (salted
    /// and slow), or null when none is set (Milestone 1.2, task 4). A PIN works only on a
    /// registered classroom tablet of the staff member's centre.
    /// </summary>
    public string? PinHash { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public bool IsCurrent(DateOnly today) => EndDate is null || EndDate >= today;
}

/// <summary>
/// The kinds of adult the ratio rules treat differently (ratio specification, R3 and R4; O. Reg.
/// 137/15, ss. 8, 10 and 11). Stored by name.
/// </summary>
public enum StaffKind
{
    /// <summary>An employee, such as an educator: counts toward the ratio.</summary>
    Employee,

    /// <summary>The centre's supervisor: counts toward the ratio only within the limits of R4.</summary>
    Supervisor,

    /// <summary>A student who is also an employee, on a placement at their own workplace: counts (since January 1, 2024).</summary>
    StudentEmployee,

    /// <summary>A student who isn't an employee, or a volunteer: never counts, and is never left alone with a child (s. 11).</summary>
    StudentOrVolunteer,

    /// <summary>A resource consultant: doesn't count (s. 10).</summary>
    ResourceConsultant,

    /// <summary>A parent standing in for an employee in a co-operative centre: counts.</summary>
    DutyParent,

    /// <summary>Other staff, such as a cook or an office administrator: doesn't count toward a ratio.</summary>
    Other,
}

/// <summary>
/// The qualification a staff member holds, as O. Reg. 137/15, s. 54 lists them (checked on
/// e-Laws, Dec 4, 2026). Section 54(1): a member in good standing of the College of Early
/// Childhood Educators, or an employee approved by a director, is qualified for any age group.
/// Section 54(2): for the junior and primary/junior school age groups, also a diploma or degree in
/// child and youth care, or in recreation and leisure services, or membership in good standing of
/// the Ontario College of Teachers. Which of these counts for which room is a rule, applied with
/// the rule pack by the ratio guard in Milestone 1.2; this records what the person holds.
/// </summary>
public enum StaffQualification
{
    None,

    /// <summary>Member in good standing of the College of Early Childhood Educators (s. 54(1)).</summary>
    RegisteredEarlyChildhoodEducator,

    /// <summary>Approved by a Ministry director (s. 54(1)).</summary>
    DirectorApproved,

    /// <summary>Diploma or degree in child and youth care: school age groups only (s. 54(2)).</summary>
    ChildAndYouthCare,

    /// <summary>Diploma or degree in recreation and leisure services: school age groups only (s. 54(2)).</summary>
    RecreationAndLeisure,

    /// <summary>Member in good standing of the Ontario College of Teachers: school age groups only (s. 54(2)).</summary>
    OntarioCertifiedTeacher,
}
