using Alaga.Data.Entities;
using Alaga.Ratios.Localization;

namespace Alaga.Data.Rules;

/// <summary>
/// The words people use for each age group. It lives in the ratio guard's library so the guard's
/// messages use the same words as the setup screens, and keeps its original namespace.
/// </summary>
public static class AgeGroupNames
{
    /// <remarks>
    /// In French (Milestone 4.4) the names are Claude's, UNVERIFIED against the French text of
    /// O. Reg. 137/15 (Règl. de l'Ont. 137/15, annexe 1), which couldn't be read from here; listed
    /// for review in docs/STATUS.md. Alberta's are Claude's too, from the regulation's English.
    /// </remarks>
    public static string Describe(AgeGroup ageGroup) => ageGroup switch
    {
        AgeGroup.Infant => Words.Of("infant"),
        AgeGroup.Toddler => Words.Of("toddler"),
        AgeGroup.Preschool => Words.Of("preschool"),
        AgeGroup.Kindergarten => Words.Of("kindergarten"),
        AgeGroup.PrimaryJuniorSchoolAge => Words.Of("primary/junior school age"),
        AgeGroup.JuniorSchoolAge => Words.Of("junior school age"),
        AgeGroup.InfantUnder12Months => Words.Of("infants under 12 months"),
        AgeGroup.Infant12To18Months => Words.Of("infants 12 to under 19 months"),
        AgeGroup.DayCare19MonthsTo2Years => Words.Of("19 months to under 3 years"),
        AgeGroup.DayCare3Years => Words.Of("3 to under 4 years"),
        AgeGroup.DayCare4YearsAndOlder => Words.Of("4 years and older"),
        AgeGroup.OutOfSchoolCare => Words.Of("out-of-school care"),
        AgeGroup.PreschoolCareUnder3Years => Words.Of("preschool care, under 3 years"),
        AgeGroup.PreschoolCare3YearsAndOlder => Words.Of("preschool care, 3 years and older"),
        _ => throw new ArgumentOutOfRangeException(nameof(ageGroup), ageGroup, null),
    };

    /// <summary>"an infant group", "a toddler group": a group of the age group, as a sentence names it.</summary>
    public static string Group(AgeGroup ageGroup) => ageGroup switch
    {
        AgeGroup.Infant => Words.Of("an infant group"),
        AgeGroup.Toddler => Words.Of("a toddler group"),
        AgeGroup.Preschool => Words.Of("a preschool group"),
        AgeGroup.Kindergarten => Words.Of("a kindergarten group"),
        AgeGroup.PrimaryJuniorSchoolAge => Words.Of("a primary/junior school age group"),
        AgeGroup.JuniorSchoolAge => Words.Of("a junior school age group"),
        AgeGroup.InfantUnder12Months => Words.Of("a group of infants under 12 months"),
        AgeGroup.Infant12To18Months => Words.Of("a group of infants 12 to under 19 months"),
        AgeGroup.DayCare19MonthsTo2Years => Words.Of("a group aged 19 months to under 3 years"),
        AgeGroup.DayCare3Years => Words.Of("a group aged 3 to under 4 years"),
        AgeGroup.DayCare4YearsAndOlder => Words.Of("a group aged 4 years and older"),
        AgeGroup.OutOfSchoolCare => Words.Of("an out-of-school care group"),
        AgeGroup.PreschoolCareUnder3Years => Words.Of("a preschool care group under 3 years"),
        AgeGroup.PreschoolCare3YearsAndOlder => Words.Of("a preschool care group aged 3 years and older"),
        _ => throw new ArgumentOutOfRangeException(nameof(ageGroup), ageGroup, null),
    };

    /// <summary>The name as a heading or a choice starts with it: "Toddler", "Infants under 12 months".</summary>
    public static string Title(AgeGroup ageGroup)
    {
        var words = Describe(ageGroup);
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>
    /// Whether the name goes before a noun, as "toddler" does in "toddler rooms" and "toddler
    /// ratio 1:5". Ontario's do. Alberta's are ages, "3 to under 4 years", and need their own sentence.
    /// </summary>
    public static bool GoesBeforeANoun(AgeGroup ageGroup) => AgeGroups.ProgramOf(ageGroup) is null;

    /// <summary>The kind of care, as a heading over its age groups: "Daycare".</summary>
    public static string Program(CareProgram program) => program switch
    {
        CareProgram.DayCare => Words.Of("Daycare"),
        CareProgram.OutOfSchoolCare => Title(AgeGroup.OutOfSchoolCare),
        CareProgram.PreschoolCare => Words.Of("Preschool care"),
        _ => throw new ArgumentOutOfRangeException(nameof(program), program, null),
    };
}
