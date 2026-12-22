using Alaga.Data.Entities;
using Alaga.Ratios;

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

        // Added in Milestone 1.2, task 2: values the pack always stood for but didn't hold yet.
        // No value the pack already held changed. Sources and UNVERIFIED notes on RulePack.
        TwoAdultsFromChildren = 6,
        TwoAdultsFromInfants = 4,
        AdultsMustBeStaff = false,
        FamilyMaxChildren = 15,
        FamilyMaxUnder24Months = 6,
        FamilyOneStaffMaxChildren = 6,
        FamilyOneStaffMaxUnder24Months = 3,
        FamilyThreeStaffAboveChildren = 10,
        FamilyThreeStaffUnderMonths = 12,

        // Added in the Alberta plan's task 4, when these stopped being the same everywhere. They were
        // in the guard's code before, with the same values.
        ReducedRatios = ReducedRatios.ArrivalDepartureAndRest,
        SupervisorAllDayBelow = 5,
        SupervisorHalfDayBelow = 7,

        // Added in the same plan's task 7: Ontario's share of qualified staff goes by who is employed.
        OnDutyRules = false,
    };

    /// <summary>
    /// One row per Schedule 1 age group, in the regulation's order. The last two numbers are the
    /// qualified-staff share: "1, 3" is one of every three staff (see RatioRule.QualifiedStaff).
    /// The reduced ratio and the mixed-age share were added in Milestone 1.2, task 2, from the
    /// licensing manual, Part 3 (sources and UNVERIFIED notes on RatioRule): infants and junior
    /// school age are never reduced.
    /// </summary>
    public static IReadOnlyList<RatioRule> Ratios2015 { get; } =
    [
        Rule(1, AgeGroup.Infant, 0, 18, 3, 10, 10, 1, 3, reduced: null, mixedAgePercent: null),
        Rule(2, AgeGroup.Toddler, 18, 30, 1, 5, 15, 1, 3, reduced: (1, 8), mixedAgePercent: 20),
        Rule(3, AgeGroup.Preschool, 30, 72, 1, 8, 24, 2, 3, reduced: (1, 12), mixedAgePercent: 20),
        Rule(4, AgeGroup.Kindergarten, 44, 84, 1, 13, 26, 1, 2, reduced: (1, 20), mixedAgePercent: 25),
        Rule(5, AgeGroup.PrimaryJuniorSchoolAge, 68, 156, 1, 15, 30, 1, 2, reduced: (1, 23), mixedAgePercent: 25),
        Rule(6, AgeGroup.JuniorSchoolAge, 108, 156, 1, 20, 20, 1, 1, reduced: null, mixedAgePercent: 25),
    ];

    private static RatioRule Rule(
        int n, AgeGroup ageGroup, int minMonths, int maxMonths, int staff, int children, int maxGroup,
        int qualified, int qualifiedOf, (int Staff, int Children)? reduced, int? mixedAgePercent) => new()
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
        ReducedStaff = reduced?.Staff,
        ReducedChildren = reduced?.Children,
        MixedAgePercent = mixedAgePercent,
        MixedAges = MixedAges.OwnWithApproval,
        SupervisorAlwaysCounts = false,
        ParentVolunteersCount = true,
    };
}
