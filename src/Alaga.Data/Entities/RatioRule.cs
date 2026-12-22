using Alaga.Ratios;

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

    /// <summary>
    /// The most children allowed in one group, or null where the rules set no maximum (Alberta's
    /// preschool care, Alta. Reg. 143/2008, s. 27.2).
    /// </summary>
    public int? MaxGroupSize { get; set; }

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

    /// <summary>
    /// Where the share goes by who is on duty (<see cref="RulePack.OnDutyRules"/>), the time of day it
    /// starts to apply, in the centre's time, or null when it applies all day. Alberta's day care:
    /// 8:30 AM (Alta. Reg. 143/2008, Schedule 1, s. 30(a)).
    /// </summary>
    public TimeOnly? QualifiedStartsAt { get; set; }

    /// <summary>...and when it stops: 4:30 PM.</summary>
    public TimeOnly? QualifiedEndsAt { get; set; }

    /// <summary>
    /// The staff side of the lowest reduced ratio the group may drop to in a reduced-ratio window
    /// (O. Reg. 137/15, s. 8(4); ratio-spec R5), or null when the group is never reduced. The
    /// manual gives toddler 1:8, preschool 1:12, kindergarten 1:20, primary/junior school age 1:23,
    /// and none for infants and junior school age:
    /// https://www.ontario.ca/document/child-care-centre-licensing-manual/part-3-ratios-and-group-size
    /// (read Dec 4, 2026). UNVERIFIED against the regulation text; see docs/STATUS.md.
    /// </summary>
    public int? ReducedStaff { get; set; }

    /// <summary>The children side of the lowest reduced ratio: the 8 in 1:8.</summary>
    public int? ReducedChildren { get; set; }

    /// <summary>
    /// The share of the group's licensed capacity, in percent, that may be younger children with
    /// the Ministry director's approval (s. 8(2), (3); ratio-spec R8), or null for none. The manual:
    /// toddler 20 (infants), preschool 20, kindergarten 25, primary/junior school age 25, junior
    /// school age 25 (same page and date; UNVERIFIED against the regulation text).
    /// </summary>
    public int? MixedAgePercent { get; set; }

    /// <summary>
    /// Whose age group sets the ratio when a room of this group holds children of several: its own
    /// (Ontario), the one most of them are in (Alberta's day care), or the youngest child's (Alberta's
    /// preschool care). Sources on <see cref="Alaga.Ratios.MixedAges"/>.
    /// </summary>
    public MixedAges MixedAges { get; set; }

    /// <summary>
    /// Whether the supervisor counts in this group whatever the centre's size: Alberta's
    /// out-of-school care (Alta. Reg. 143/2008, Schedule 1, s. 27.1(2)) and preschool care, whose
    /// ratio counts every staff member (s. 27.2(1)).
    /// </summary>
    public bool SupervisorAlwaysCounts { get; set; }

    /// <summary>
    /// Whether a parent helping out counts: Ontario's duty parents (ratio-spec R3), and parent
    /// volunteers in Alberta's preschool care (Schedule 1, s. 27.2(2)), but not in its other programs.
    /// </summary>
    public bool ParentVolunteersCount { get; set; }

    /// <summary>The ratio as people read it, for example "1:5".</summary>
    public string RatioText => $"{Staff}:{Children}";

    /// <summary>The qualified-staff share as people read it, for example "2 of 3 staff".</summary>
    public string QualifiedStaffText => $"{QualifiedStaff} of {QualifiedStaffOf} staff";
}
