namespace Alaga.Data.Entities;

/// <summary>
/// The age groups of each province's rules. A room serves one of them, from its centre's province:
/// a province's rule pack holds the groups it uses. Stored by name in the database, so the order
/// can change without a migration there; tablets keep their copy of the day by number, so a new
/// group goes at the end. It lives in the ratio guard's library, which has no other dependencies,
/// and keeps its original namespace so the data model and the guard share one type.
/// </summary>
public enum AgeGroup
{
    // Ontario: O. Reg. 137/15, Schedule 1.

    /// <summary>Under 18 months.</summary>
    Infant,

    /// <summary>18 to 30 months.</summary>
    Toddler,

    /// <summary>30 months to 6 years.</summary>
    Preschool,

    /// <summary>44 months to 7 years.</summary>
    Kindergarten,

    /// <summary>68 months to 13 years.</summary>
    PrimaryJuniorSchoolAge,

    /// <summary>9 to 13 years.</summary>
    JuniorSchoolAge,

    // Alberta: Early Learning and Child Care Regulation (Alta. Reg. 143/2008), s. 27 for daycare,
    // s. 27.1 for out-of-school care and s. 27.2 for preschool care. See AlbertaRules.

    /// <summary>Daycare: infants under 12 months.</summary>
    InfantUnder12Months,

    /// <summary>Daycare: infants 12 months to under 19 months.</summary>
    Infant12To18Months,

    /// <summary>Daycare: 19 months to under 3 years.</summary>
    DayCare19MonthsTo2Years,

    /// <summary>Daycare: 3 years to under 4 years.</summary>
    DayCare3Years,

    /// <summary>Daycare: 4 years and older.</summary>
    DayCare4YearsAndOlder,

    /// <summary>Out-of-school care: kindergarten and school-aged children together.</summary>
    OutOfSchoolCare,

    /// <summary>Preschool care, under 4 hours a day: 19 months to under 3 years.</summary>
    PreschoolCareUnder3Years,

    /// <summary>Preschool care, under 4 hours a day: 3 years and older.</summary>
    PreschoolCare3YearsAndOlder,
}

/// <summary>
/// The kind of care a room gives, in a province whose rules differ by it. Alberta licenses each
/// (Early Learning and Child Care Regulation, s. 1): day care, out-of-school care and pre-school care.
/// </summary>
public enum CareProgram
{
    /// <summary>Infants, pre-school and kindergarten children, 4 or more hours a day.</summary>
    DayCare,

    /// <summary>Kindergarten and school-aged children, before and after school and on days off.</summary>
    OutOfSchoolCare,

    /// <summary>Pre-school children, under 4 hours a day.</summary>
    PreschoolCare,
}

/// <summary>What Alaga needs to know about an age group besides its numbers, which are in the rule packs.</summary>
public static class AgeGroups
{
    /// <summary>
    /// Whether the group is for infants: under 18 months in Ontario (O. Reg. 137/15, Schedule 1),
    /// under 19 months in Alberta (Alta. Reg. 143/2008, Schedule 1, s. 1).
    /// </summary>
    public static bool IsInfant(AgeGroup ageGroup) =>
        ageGroup is AgeGroup.Infant or AgeGroup.InfantUnder12Months or AgeGroup.Infant12To18Months;

    /// <summary>The program a room of this group belongs to, or null where the rules don't tell programs apart (Ontario).</summary>
    public static CareProgram? ProgramOf(AgeGroup ageGroup) => ageGroup switch
    {
        AgeGroup.InfantUnder12Months or AgeGroup.Infant12To18Months or AgeGroup.DayCare19MonthsTo2Years
            or AgeGroup.DayCare3Years or AgeGroup.DayCare4YearsAndOlder => CareProgram.DayCare,
        AgeGroup.OutOfSchoolCare => CareProgram.OutOfSchoolCare,
        AgeGroup.PreschoolCareUnder3Years or AgeGroup.PreschoolCare3YearsAndOlder => CareProgram.PreschoolCare,
        _ => null,
    };
}
