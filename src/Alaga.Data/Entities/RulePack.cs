namespace Alaga.Data.Entities;

/// <summary>
/// One version of a province's childcare rules, in force from <see cref="EffectiveFrom"/> until
/// <see cref="EffectiveTo"/> (open-ended when null). The rules are data, not code, because they
/// change: a new version is a new pack, and the old one stays for the dates it covered.
/// Milestone 0.3 holds ratios and group sizes; fee caps and deadlines join it later.
/// </summary>
public class RulePack
{
    public Guid Id { get; set; }

    /// <summary>The two-letter province code, for example "ON".</summary>
    public required string Province { get; set; }

    public required string Name { get; set; }

    /// <summary>The first day the pack applies.</summary>
    public DateOnly EffectiveFrom { get; set; }

    /// <summary>The last day the pack applies, or null while it is current.</summary>
    public DateOnly? EffectiveTo { get; set; }

    /// <summary>Where the rules come from, so a director can check them.</summary>
    public required string Source { get; set; }

    /// <summary>
    /// The minimum adults on the premises (O. Reg. 137/15, s. 8(6); ratio-spec R6): two adults once
    /// this many children who aren't in an infant group are present, otherwise one. Ontario: 6.
    /// From the manual, Part 3
    /// (https://www.ontario.ca/document/child-care-centre-licensing-manual/part-3-ratios-and-group-size,
    /// read Dec 4, 2026). UNVERIFIED against the regulation text; see docs/STATUS.md.
    /// </summary>
    public required int TwoAdultsFromChildren { get; set; }

    /// <summary>
    /// Two adults on the premises once this many infants are present, otherwise one. Ontario: 4
    /// (same source). Null where the rules count every child together, infants too: Alberta has two
    /// adults from 7 children of any age (<see cref="Rules.AlbertaRules"/>).
    /// </summary>
    public required int? TwoAdultsFromInfants { get; set; }

    // Family age groups (O. Reg. 137/15, s. 8.1 and Schedule 4; ratio-spec R9), from the manual,
    // Part 3, which doesn't reproduce Schedule 4's table: UNVERIFIED. Null when a pack has none.

    /// <summary>The most children in a family age group: 15.</summary>
    public int? FamilyMaxChildren { get; set; }

    /// <summary>The most of them younger than 24 months: 6.</summary>
    public int? FamilyMaxUnder24Months { get; set; }

    /// <summary>One staff is enough up to this many children...: 6.</summary>
    public int? FamilyOneStaffMaxChildren { get; set; }

    /// <summary>...when no more than this many are younger than 24 months: 3.</summary>
    public int? FamilyOneStaffMaxUnder24Months { get; set; }

    /// <summary>Three staff past this many children when any is younger than <see cref="FamilyThreeStaffUnderMonths"/>: 10.</summary>
    public int? FamilyThreeStaffAboveChildren { get; set; }

    /// <summary>The age, in months, below which a child brings in the three-staff line: 12.</summary>
    public int? FamilyThreeStaffUnderMonths { get; set; }

    public List<RatioRule> RatioRules { get; } = [];
}
