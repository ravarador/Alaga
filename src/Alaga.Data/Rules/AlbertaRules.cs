using Alaga.Data.Entities;
using Alaga.Ratios;

namespace Alaga.Data.Rules;

/// <summary>
/// Alberta's ratios and group sizes from the Early Learning and Child Care Regulation (Alta. Reg.
/// 143/2008), Schedule 1: s. 27 for daycare, s. 27.1 for out-of-school care and s. 27.2 for preschool
/// care, in force since February 1, 2021. The section numbers here are all Schedule 1's. The ids are
/// fixed so the migration can seed them. A rule change is a new pack in a new migration, never an
/// edit here. How the guard applies them, and which readings are Alaga's, is in
/// docs/design/ratio-spec-alberta.md.
/// <para>
/// Read on Dec 22, 2026 in three places that agree: the province's Child Care Licensing Handbook
/// (September 2025), its summary of the February 2021 changes, and a copy of the regulation current
/// to September 30, 2025. The King's Printer's own text was offline that day, so it is still to be
/// compared, and an Alberta director still has to check the numbers: docs/STATUS.md, under "Alberta".
/// </para>
/// </summary>
public static class AlbertaRules
{
    public static readonly Guid Pack2021Id = new("7a1c3f0e-5b2d-4e61-9f0a-202102010000");

    public static RulePack Pack2021 { get; } = new()
    {
        Id = Pack2021Id,
        Province = Provinces.Alberta,
        Name = "Alberta Early Learning and Child Care Regulation, ss. 27 to 28",
        EffectiveFrom = new DateOnly(2021, 2, 1),
        EffectiveTo = null,
        Source = "https://kings-printer.alberta.ca/documents/Regs/2008_143.pdf",

        // S. 28(1): at least two adult staff members once 7 or more children are there, whatever their
        // ages. Volunteers aren't staff members, except a parent's in preschool care (s. 28(2)).
        TwoAdultsFromChildren = 7,
        TwoAdultsFromInfants = null,
        AdultsMustBeStaff = true,

        // S. 27(2): the second ratio is for rest periods, and there is none for arrival or departure.
        ReducedRatios = ReducedRatios.RestOnly,

        // S. 27(6): in daycare the supervisor counts while the program's licensed capacity needs fewer
        // than 7 full-time primary staff. There is no half day in between.
        SupervisorAllDayBelow = 7,
        SupervisorHalfDayBelow = 7,

        // S. 27(4): with 3 or more infants, none joins a combined group from 8:30 AM to 4:30 PM.
        InfantsApartFrom = 3,
        InfantsApartStartsAt = new TimeOnly(8, 30),
        InfantsApartEndsAt = new TimeOnly(16, 30),

        // Ss. 25, 26 and 30 to 30.2: who has to be on duty while children are there.
        OnDutyRules = true,

        // Alberta has no family age group; mixed groups follow s. 27(3).
    };

    /// <summary>
    /// One row per age group, in the regulation's order. The reduced ratio is the one for rest
    /// periods (s. 27(2)); out-of-school care and preschool care have none. The ages are in whole
    /// months: a child of "less than 19 months" is one of 18 months or younger. The regulation gives
    /// the oldest groups no upper age, so theirs are Alaga's, used only to place a child on the
    /// waitlist: under 7 years in daycare and preschool care, which are for children who aren't in
    /// Grade 1 yet, and under 13 in out-of-school care, the handbook's age for a child. The
    /// qualified share is ss. 30 to 30.2: one of every three primary staff in daycare, from 8:30 AM to
    /// 4:30 PM, and one of every four in the other two at all times, is certified at Level 2 or higher.
    /// </summary>
    public static IReadOnlyList<RatioRule> Ratios2021 { get; } =
    [
        Rule(1, AgeGroup.InfantUnder12Months, 0, 12, 3, 6, qualifiedOf: 3, atRest: 6),
        Rule(2, AgeGroup.Infant12To18Months, 12, 19, 4, 8, qualifiedOf: 3, atRest: 8),
        Rule(3, AgeGroup.DayCare19MonthsTo2Years, 19, 36, 6, 12, qualifiedOf: 3, atRest: 12),
        Rule(4, AgeGroup.DayCare3Years, 36, 48, 8, 16, qualifiedOf: 3, atRest: 16),
        Rule(5, AgeGroup.DayCare4YearsAndOlder, 48, 84, 10, 20, qualifiedOf: 3, atRest: 20),
        Rule(6, AgeGroup.OutOfSchoolCare, 48, 156, 15, 30, qualifiedOf: 4, atRest: null),
        Rule(7, AgeGroup.PreschoolCareUnder3Years, 19, 36, 6, null, qualifiedOf: 4, atRest: null),
        Rule(8, AgeGroup.PreschoolCare3YearsAndOlder, 36, 84, 12, null, qualifiedOf: 4, atRest: null),
    ];

    /// <summary>
    /// The sections of the regulation's Schedule 1 that a row's numbers come from: the ratio, the
    /// rest ratio and the group size, then the share of qualified staff. Shown beside the numbers on
    /// Rooms, so a director can check each against the official text.
    /// </summary>
    public static string SectionsOf(AgeGroup ageGroup) => AgeGroups.ProgramOf(ageGroup) switch
    {
        CareProgram.DayCare => "ss. 27(1), 27(2), 30(a)",
        CareProgram.OutOfSchoolCare => "ss. 27.1, 30.1(a)",
        CareProgram.PreschoolCare => "ss. 27.2(1), 30.2(1)(a)",
        _ => throw new ArgumentOutOfRangeException(nameof(ageGroup), ageGroup, "Not one of Alberta's age groups."),
    };

    // Every Alberta ratio is one staff member to so many children.
    private static RatioRule Rule(
        int n, AgeGroup ageGroup, int minMonths, int maxMonths, int children, int? maxGroup, int qualifiedOf, int? atRest) => new()
    {
        Id = new Guid($"7a1c3f0e-5b2d-4e61-9f0a-0000000002{n:D2}"),
        RulePackId = Pack2021Id,
        AgeGroup = ageGroup,
        MinAgeMonths = minMonths,
        MaxAgeMonths = maxMonths,
        Staff = 1,
        Children = children,
        MaxGroupSize = maxGroup,
        QualifiedStaff = 1,
        QualifiedStaffOf = qualifiedOf,
        QualifiedStartsAt = AgeGroups.ProgramOf(ageGroup) == CareProgram.DayCare ? new TimeOnly(8, 30) : null,
        QualifiedEndsAt = AgeGroups.ProgramOf(ageGroup) == CareProgram.DayCare ? new TimeOnly(16, 30) : null,
        ReducedStaff = atRest is null ? null : 1,
        ReducedChildren = atRest,
        MixedAgePercent = null,

        // S. 27(3) for daycare; out-of-school care has a single group for every age. Preschool care's
        // section says nothing about mixed ages, so Alaga takes the stricter: the youngest child's.
        MixedAges = AgeGroups.ProgramOf(ageGroup) == CareProgram.PreschoolCare ? MixedAges.Youngest : MixedAges.Majority,

        // S. 27.1(2) for out-of-school care. Preschool care's ratio counts staff members, not primary
        // staff members (s. 27.2(1)), and its parent volunteers (s. 27.2(2)).
        SupervisorAlwaysCounts = AgeGroups.ProgramOf(ageGroup) != CareProgram.DayCare,
        ParentVolunteersCount = AgeGroups.ProgramOf(ageGroup) == CareProgram.PreschoolCare,
    };
}
