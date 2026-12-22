using Alaga.Ratios;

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

    /// <summary>
    /// Whether the adults on the premises have to be staff members. Alberta: yes, except that a
    /// parent volunteer is one in preschool care (Alta. Reg. 143/2008, Schedule 1, s. 28(1) and (2)).
    /// Ontario: Alaga counts anyone signed in to a room, as it always has (ratio-spec R6).
    /// </summary>
    public required bool AdultsMustBeStaff { get; set; }

    /// <summary>
    /// When a room may run at its reduced ratio. Ontario: at arrival, departure and rest (s. 8(4);
    /// ratio-spec R5). Alberta: during rest periods only (Alta. Reg. 143/2008, Schedule 1, s. 27(2)).
    /// </summary>
    public required ReducedRatios ReducedRatios { get; set; }

    /// <summary>
    /// The supervisor counts toward the ratio all day while the centre needs fewer full-time staff
    /// than this. Ontario: 5 (s. 8(5); ratio-spec R4). Alberta: 7 (Schedule 1, s. 27(6)).
    /// </summary>
    public required int SupervisorAllDayBelow { get; set; }

    /// <summary>
    /// ...and up to half the day while it needs fewer than this. Ontario: 7 (same source). Alberta
    /// has no half day, so it is the same number as <see cref="SupervisorAllDayBelow"/>.
    /// </summary>
    public required int SupervisorHalfDayBelow { get; set; }

    // Infants kept out of groups of mixed ages (Alberta: Schedule 1, s. 27(4)). Null when a pack
    // has no such rule: Ontario's is the approval for younger children (RatioRule.MixedAgePercent).

    /// <summary>The rule applies once a centre cares for this many infants: 3.</summary>
    public int? InfantsApartFrom { get; set; }

    /// <summary>When it starts each day, in the centre's time: 8:30 AM.</summary>
    public TimeOnly? InfantsApartStartsAt { get; set; }

    /// <summary>When it ends: 4:30 PM.</summary>
    public TimeOnly? InfantsApartEndsAt { get; set; }

    /// <summary>
    /// Whether the rules say who has to be on duty while children are there, beyond the ratios.
    /// Alberta: a share of the staff at Level 2 or higher, the program supervisor or someone in their
    /// place, someone with first aid, and an adult to supervise anyone under 18 (Schedule 1, ss. 25,
    /// 26 and 30 to 30.2; <see cref="StaffingGuard"/>). Ontario's share of qualified staff goes by who
    /// is employed for the group (ratio-spec R7).
    /// </summary>
    public required bool OnDutyRules { get; set; }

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
