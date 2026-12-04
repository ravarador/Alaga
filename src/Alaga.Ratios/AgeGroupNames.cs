using Alaga.Data.Entities;

namespace Alaga.Data.Rules;

/// <summary>
/// The words people use for each age group. It lives in the ratio guard's library so the guard's
/// messages use the same words as the setup screens, and keeps its original namespace.
/// </summary>
public static class AgeGroupNames
{
    public static string Describe(AgeGroup ageGroup) => ageGroup switch
    {
        AgeGroup.Infant => "infant",
        AgeGroup.Toddler => "toddler",
        AgeGroup.Preschool => "preschool",
        AgeGroup.Kindergarten => "kindergarten",
        AgeGroup.PrimaryJuniorSchoolAge => "primary/junior school age",
        AgeGroup.JuniorSchoolAge => "junior school age",
        _ => throw new ArgumentOutOfRangeException(nameof(ageGroup), ageGroup, null),
    };
}
