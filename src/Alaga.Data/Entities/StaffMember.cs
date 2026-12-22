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
    /// registration number; for an approval, its reference; in Alberta, the number on their early
    /// childhood educator certificate. Kept for the licensing inspection.
    /// </summary>
    public string? QualificationReference { get; set; }

    /// <summary>
    /// The day a younger staff member or volunteer turns 18, or null for an adult. Kept only where
    /// the rules treat people under 18 differently (Alberta: Alta. Reg. 143/2008, Schedule 1,
    /// s. 25(1.1) and s. 28(1)), and as a day rather than a date of birth, so nothing has to be
    /// changed on the birthday and no adult's age is asked for.
    /// </summary>
    public DateOnly? TurnsEighteenOn { get; set; }

    /// <summary>
    /// Whether the person is designated to take the program supervisor's place while they are away
    /// (Alberta: Schedule 1, s. 26(2) and (4)).
    /// </summary>
    public bool StandsInForSupervisor { get; set; }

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

    /// <summary>Whether the person is 18 or older on a day.</summary>
    public bool IsAdult(DateOnly day) => TurnsEighteenOn is null || TurnsEighteenOn <= day;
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

    /// <summary>
    /// A parent standing in for an employee in a co-operative centre: counts. In Alberta, a parent
    /// volunteer: counts in preschool care only (Alta. Reg. 143/2008, Schedule 1, s. 27.2(2)).
    /// </summary>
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
/// <para>
/// Alberta certifies early childhood educators at three levels instead (the province's Early
/// Childhood Educators Certification Guide, August 2026; Alta. Reg. 143/2008, Schedule 1, ss. 26 and
/// 29 to 30.2). Which of a province's qualifications a form offers is in <c>StaffService</c>.
/// </para>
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

    /// <summary>Alberta: certified as a Level 1 early childhood educator, the least an educator needs (s. 29).</summary>
    EarlyChildhoodEducatorLevel1,

    /// <summary>Alberta: Level 2, which a share of the educators on duty must have or exceed (ss. 30 to 30.2).</summary>
    EarlyChildhoodEducatorLevel2,

    /// <summary>Alberta: Level 3, which the program supervisor must have in day care and out-of-school care (s. 26).</summary>
    EarlyChildhoodEducatorLevel3,
}

public static class StaffQualifications
{
    /// <summary>
    /// Whether a person counts toward the share of qualified staff a rule pack asks for: any of
    /// Ontario's qualifications, and in Alberta Level 2 or higher.
    /// </summary>
    public static bool IsQualified(StaffQualification qualification) =>
        qualification is not (StaffQualification.None or StaffQualification.EarlyChildhoodEducatorLevel1);

    /// <summary>The level of an Alberta certificate, 1 to 3, or null for anything else.</summary>
    public static int? LevelOf(StaffQualification qualification) => qualification switch
    {
        StaffQualification.EarlyChildhoodEducatorLevel1 => 1,
        StaffQualification.EarlyChildhoodEducatorLevel2 => 2,
        StaffQualification.EarlyChildhoodEducatorLevel3 => 3,
        _ => null,
    };
}
