using Alaga.Data.Entities;

namespace Alaga.Data.Rules;

/// <summary>
/// Alberta's ratios and group sizes from the Early Learning and Child Care Regulation (Alta. Reg.
/// 143/2008): s. 27 for daycare, s. 27.1 for out-of-school care and s. 27.2 for preschool care, in
/// force since February 1, 2021. The ids are fixed so the migration can seed them. A rule change is
/// a new pack in a new migration, never an edit here.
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

        // S. 28(1): at least two staff once 7 or more children are there, whatever their ages.
        TwoAdultsFromChildren = 7,
        TwoAdultsFromInfants = null,

        // Alberta has no family age group; mixed groups follow s. 27(3).
    };

    /// <summary>
    /// One row per age group, in the regulation's order. The reduced ratio is the one for rest
    /// periods (s. 27(2)); out-of-school care and preschool care have none. The ages are in whole
    /// months: a child of "less than 19 months" is one of 18 months or younger. The regulation gives
    /// the oldest groups no upper age, so theirs are Alaga's, used only to place a child on the
    /// waitlist: under 7 years in daycare and preschool care, which are for children who aren't in
    /// Grade 1 yet, and under 13 in out-of-school care, the handbook's age for a child. The
    /// qualified share is s. 30: one of every three primary staff in daycare, and one of every four
    /// in the other two, is certified at Level 2 or higher.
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
        ReducedStaff = atRest is null ? null : 1,
        ReducedChildren = atRest,
        MixedAgePercent = null,
    };
}
