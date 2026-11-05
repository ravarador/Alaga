namespace Alaga.Data.Entities;

/// <summary>
/// The staff-to-children ratio and maximum group size for one age group in a rule pack.
/// For example, Ontario toddlers: 1 staff to 5 children, at most 15 children in a group.
/// </summary>
public class RatioRule
{
    public Guid Id { get; set; }

    public Guid RulePackId { get; set; }

    public RulePack RulePack { get; set; } = null!;

    public AgeGroup AgeGroup { get; set; }

    /// <summary>The youngest age in the group, in months.</summary>
    public int MinAgeMonths { get; set; }

    /// <summary>The oldest age in the group, in months (exclusive).</summary>
    public int MaxAgeMonths { get; set; }

    /// <summary>The staff side of the ratio: the 3 in 3:10.</summary>
    public int Staff { get; set; }

    /// <summary>The children side of the ratio: the 10 in 3:10.</summary>
    public int Children { get; set; }

    /// <summary>The most children allowed in one group.</summary>
    public int MaxGroupSize { get; set; }

    /// <summary>The qualified side of the qualified to non-qualified staff ratio: the 1 in 1:3.</summary>
    public int QualifiedStaff { get; set; }

    /// <summary>The non-qualified side of the qualified to non-qualified staff ratio: the 3 in 1:3.</summary>
    public int NonQualifiedStaff { get; set; }

    /// <summary>The ratio as people read it, for example "1:5".</summary>
    public string RatioText => $"{Staff}:{Children}";
}
