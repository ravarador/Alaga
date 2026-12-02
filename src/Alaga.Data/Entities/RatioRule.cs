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

    /// <summary>
    /// How many staff must be qualified (section 54 of O. Reg. 137/15) out of every
    /// <see cref="QualifiedStaffOf"/> staff in the group: the 2 in "2 of 3". Schedule 1, column 4
    /// gives this as a share of the staff, not a qualified-to-unqualified ratio (audit H2).
    /// Cross-check from the Ministry's licensing manual, Part 3.2: a preschool group of 17 or
    /// more children (3 staff at 1:8) needs two qualified staff, which is 2 of 3.
    /// https://www.ontario.ca/document/child-care-centre-licensing-manual/part-3-ratios-and-group-size
    /// UNVERIFIED against the regulation text itself; see docs/STATUS.md.
    /// </summary>
    public int QualifiedStaff { get; set; }

    /// <summary>The staff count <see cref="QualifiedStaff"/> is out of: the 3 in "2 of 3".</summary>
    public int QualifiedStaffOf { get; set; }

    /// <summary>The ratio as people read it, for example "1:5".</summary>
    public string RatioText => $"{Staff}:{Children}";

    /// <summary>The qualified-staff share as people read it, for example "2 of 3 staff".</summary>
    public string QualifiedStaffText => $"{QualifiedStaff} of {QualifiedStaffOf} staff";
}
