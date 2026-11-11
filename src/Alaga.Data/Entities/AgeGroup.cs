namespace Alaga.Data.Entities;

/// <summary>
/// The age groups of Ontario's O. Reg. 137/15, Schedule 1. A room serves one of them.
/// Stored by name, so the order can change without a migration.
/// </summary>
public enum AgeGroup
{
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
}
