using Alaga.Data.Entities;

namespace Alaga.Data.Rules;

/// <summary>
/// Ontario's ratios and group sizes from O. Reg. 137/15, s. 8 and Schedule 1, loaded into the
/// database as the first rule pack by the RoomsAndRatios migration. The ids are fixed so the
/// migration can seed them. A rule change is a new pack in a new migration, never an edit here.
/// </summary>
public static class OntarioRules
{
    public static readonly Guid Pack2015Id = new("7a1c3f0e-5b2d-4e61-9f0a-201508310000");

    public static RulePack Pack2015 { get; } = new()
    {
        Id = Pack2015Id,
        Province = Provinces.Ontario,
        Name = "Ontario O. Reg. 137/15, Schedule 1",
        EffectiveFrom = new DateOnly(2015, 8, 31),
        EffectiveTo = null,
        Source = "https://www.ontario.ca/laws/regulation/150137",
    };

    /// <summary>
    /// One row per Schedule 1 age group, in the regulation's order. The last two numbers are the
    /// qualified-staff share: "1, 3" is one of every three staff (see RatioRule.QualifiedStaff).
    /// </summary>
    public static IReadOnlyList<RatioRule> Ratios2015 { get; } =
    [
        Rule(1, AgeGroup.Infant, 0, 18, 3, 10, 10, 1, 3),
        Rule(2, AgeGroup.Toddler, 18, 30, 1, 5, 15, 1, 3),
        Rule(3, AgeGroup.Preschool, 30, 72, 1, 8, 24, 2, 3),
        Rule(4, AgeGroup.Kindergarten, 44, 84, 1, 13, 26, 1, 2),
        Rule(5, AgeGroup.PrimaryJuniorSchoolAge, 68, 156, 1, 15, 30, 1, 2),
        Rule(6, AgeGroup.JuniorSchoolAge, 108, 156, 1, 20, 20, 1, 1),
    ];

    private static RatioRule Rule(
        int n, AgeGroup ageGroup, int minMonths, int maxMonths, int staff, int children, int maxGroup,
        int qualified, int qualifiedOf) => new()
    {
        Id = new Guid($"7a1c3f0e-5b2d-4e61-9f0a-0000000001{n:D2}"),
        RulePackId = Pack2015Id,
        AgeGroup = ageGroup,
        MinAgeMonths = minMonths,
        MaxAgeMonths = maxMonths,
        Staff = staff,
        Children = children,
        MaxGroupSize = maxGroup,
        QualifiedStaff = qualified,
        QualifiedStaffOf = qualifiedOf,
    };
}
