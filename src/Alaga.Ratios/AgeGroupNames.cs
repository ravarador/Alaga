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
    /// for review in docs/STATUS.md.
    /// </remarks>
    public static string Describe(AgeGroup ageGroup) => ageGroup switch
    {
        AgeGroup.Infant => Words.Of("infant"),
        AgeGroup.Toddler => Words.Of("toddler"),
        AgeGroup.Preschool => Words.Of("preschool"),
        AgeGroup.Kindergarten => Words.Of("kindergarten"),
        AgeGroup.PrimaryJuniorSchoolAge => Words.Of("primary/junior school age"),
        AgeGroup.JuniorSchoolAge => Words.Of("junior school age"),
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
        _ => throw new ArgumentOutOfRangeException(nameof(ageGroup), ageGroup, null),
    };
}
