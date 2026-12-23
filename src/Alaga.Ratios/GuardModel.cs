using Alaga.Data.Entities;
using Alaga.Ratios.Localization;

namespace Alaga.Ratios;

/// <summary>
/// Whose age group sets the ratio and the largest group when a room holds children of several: a
/// rule pack has one of these for each age group.
/// </summary>
public enum MixedAges
{
    /// <summary>
    /// The room's own, with younger children only on the Ministry director's approval and up to a
    /// share of the room; past that, the youngest child's. Ontario (O. Reg. 137/15, s. 7(2) and
    /// s. 8(2) and (3)).
    /// </summary>
    OwnWithApproval,

    /// <summary>
    /// The one most of the children are in, whatever the room is for. Alberta's day care (Alta. Reg.
    /// 143/2008, Schedule 1, s. 27(3)). When two are equal it is the younger one, as the province's
    /// licensing handbook says; when none of three or more holds over half, the youngest (see
    /// docs/design/ratio-spec-alberta.md, A4).
    /// </summary>
    Majority,

    /// <summary>
    /// The youngest child's. Alberta's preschool care, whose ratios go by age with no rule for a
    /// mixed group (s. 27.2): the stricter reading.
    /// </summary>
    Youngest,
}

/// <summary>When a room may run at its reduced ratio: a rule pack has one of these.</summary>
public enum ReducedRatios
{
    /// <summary>At arrival, at departure and at rest, as Ontario sets the windows (<see cref="ReducedRatioWindows"/>).</summary>
    ArrivalDepartureAndRest,

    /// <summary>Only while the children rest, as in Alberta's day care (<see cref="RestRatio"/>).</summary>
    RestOnly,
}

/// <summary>
/// One age group's rule from the rule pack in force that day, as the guard needs it. The web app
/// fills it from the database's rule pack; the tablet app fills it from its cached copy. What a
/// copy made before Alberta leaves out has Ontario's value.
/// </summary>
/// <param name="Staff">The staff side of the ratio: the 1 in 1:5.</param>
/// <param name="Children">The children side: the 5 in 1:5.</param>
/// <param name="MaxGroupSize">The most children in one group, or null where the rules set no maximum (Alberta's preschool care).</param>
/// <param name="ReducedStaff">The staff side of the lowest reduced ratio, or null when the group is never reduced.</param>
/// <param name="ReducedChildren">The children side of the lowest reduced ratio.</param>
/// <param name="MixedAgePercent">The share of younger children a group may hold with the Ministry director's approval, or null for none.</param>
/// <param name="MixedAges">Whose age group sets the rules when the room holds several.</param>
/// <param name="SupervisorAlwaysCounts">Whether the supervisor counts in this group whatever the centre's size (Alberta's out-of-school care and preschool care).</param>
/// <param name="ParentVolunteersCount">Whether a parent helping out counts: Ontario's duty parents, and parent volunteers in Alberta's preschool care.</param>
/// <param name="QualifiedFrom">Where the share of qualified staff goes by who is on duty, when it starts to apply each day, or null for all day (<see cref="StaffingGuard"/>).</param>
/// <param name="QualifiedUntil">...and when it stops.</param>
public sealed record GuardRule(
    AgeGroup AgeGroup, int MinAgeMonths, int MaxAgeMonths,
    int Staff, int Children, int? MaxGroupSize,
    int QualifiedStaff, int QualifiedStaffOf,
    int? ReducedStaff = null, int? ReducedChildren = null, int? MixedAgePercent = null,
    MixedAges MixedAges = MixedAges.OwnWithApproval, bool SupervisorAlwaysCounts = false, bool ParentVolunteersCount = true,
    TimeOnly? QualifiedFrom = null, TimeOnly? QualifiedUntil = null)
{
    public bool MayBeReduced => ReducedStaff is not null && ReducedChildren is not null;
}

/// <summary>
/// Schedule 4's family age group rule (ratio-spec R9), from the rule pack. A family age group is
/// never reduced.
/// </summary>
/// <param name="MaxChildren">The most children in the group: 15.</param>
/// <param name="MaxUnder24Months">The most of them younger than 24 months: 6.</param>
/// <param name="OneStaffMaxChildren">One staff is enough up to this many children: 6.</param>
/// <param name="OneStaffMaxUnder24Months">...if no more than this many are younger than 24 months: 3.</param>
/// <param name="ThreeStaffAboveChildren">Past this many children, with any child younger than <paramref name="ThreeStaffUnderMonths"/>, three staff: 10.</param>
/// <param name="ThreeStaffUnderMonths">12.</param>
public sealed record FamilyGroupRule(
    int MaxChildren, int MaxUnder24Months,
    int OneStaffMaxChildren, int OneStaffMaxUnder24Months,
    int ThreeStaffAboveChildren, int ThreeStaffUnderMonths);

/// <summary>
/// The hours in which a centre keeps infants out of groups of mixed ages, once it cares for this
/// many: Alberta, 3 infants, from 8:30 AM to 4:30 PM (Alta. Reg. 143/2008, Schedule 1, s. 27(4)).
/// </summary>
public sealed record InfantsApartRule(int FromInfants, TimeOnly From, TimeOnly Until);

/// <summary>
/// The rules in force for a centre on one day: one per age group, the premises minimums (R6) and
/// the family age group rule (R9), all from the rule pack. What a tablet's copy made before Alberta
/// leaves out has Ontario's value.
/// </summary>
/// <param name="TwoAdultsFromChildren">Two adults on the premises from this many children who aren't infants: 6.</param>
/// <param name="TwoAdultsFromInfants">
/// Two adults on the premises from this many infants: 4. Null where the rules count every child
/// together, infants too (Alberta: from 7 children of any age).
/// </param>
/// <param name="AdultsMustBeStaff">Whether those adults are staff members only (Alberta), or anyone signed in, a volunteer too (Ontario).</param>
/// <param name="Province">Whose rules these are, by its two-letter code: what a finding cites.</param>
/// <param name="ReducedRatios">When a room may run at its reduced ratio.</param>
/// <param name="SupervisorAllDayBelow">The supervisor counts all day while the centre needs fewer full-time staff than this (R4): 5 in Ontario, 7 in Alberta.</param>
/// <param name="SupervisorHalfDayBelow">...and up to half the day while it needs fewer than this: 7. In Alberta there is no such middle, so it is the same number.</param>
/// <param name="InfantsApart">When infants stay out of mixed groups, or null where the rules don't say.</param>
/// <param name="OnDutyRules">Whether the rules say who has to be on duty while children are there, beyond the ratios (Alberta, <see cref="StaffingGuard"/>).</param>
public sealed record GuardRules(
    IReadOnlyList<GuardRule> Rules,
    int TwoAdultsFromChildren,
    int? TwoAdultsFromInfants,
    FamilyGroupRule? Family = null,
    string Province = Provinces.Ontario,
    ReducedRatios ReducedRatios = ReducedRatios.ArrivalDepartureAndRest,
    int SupervisorAllDayBelow = 5,
    int SupervisorHalfDayBelow = 7,
    InfantsApartRule? InfantsApart = null,
    bool AdultsMustBeStaff = false,
    bool OnDutyRules = false)
{
    public GuardRule For(AgeGroup ageGroup) =>
        Rules.FirstOrDefault(r => r.AgeGroup == ageGroup)
        ?? throw new InvalidOperationException($"The rule pack has no rule for {ageGroup}.");
}

/// <summary>What a person signed in to a room is, for counting (ratio-spec R3, O. Reg. 137/15 ss. 8, 10, 11).</summary>
public enum AdultKind
{
    /// <summary>An employee: counts.</summary>
    Employee,

    /// <summary>The centre's supervisor: counts within R4's limits.</summary>
    Supervisor,

    /// <summary>A student who is an employee doing a placement at their own workplace: counts (since January 1, 2024).</summary>
    EmployeeStudent,

    /// <summary>A duty parent standing in for an employee in a co-operative: counts. In Alberta, a parent volunteer: counts in preschool care only.</summary>
    DutyParent,

    /// <summary>A volunteer: doesn't count, and may never be left alone with children (s. 11).</summary>
    Volunteer,

    /// <summary>A student who isn't an employee: doesn't count, and may never be left alone with children (s. 11).</summary>
    Student,

    /// <summary>A resource consultant: doesn't count (s. 10).</summary>
    ResourceConsultant,
}

/// <summary>A person signed in to a room.</summary>
/// <param name="MayBeAlone">
/// Whether they may be alone with the children. False in Alberta for someone under 18, and for
/// someone new until their record check and first certificate are in (Alta. Reg. 143/2008,
/// Schedule 1, ss. 25(1)(a) and (2), 29(2) and 30.2(2)).
/// </param>
public sealed record AdultInRoom(string Name, AdultKind Kind, bool IsQualified = false, bool MayBeAlone = true);

/// <summary>A child in a room, by age in whole months on the day.</summary>
/// <param name="IsResting">
/// Whether the child is lying down to rest, where that changes the ratio: true while a nap of
/// theirs is logged, false once they got up from one during the room's rest period, null when
/// nothing is logged (<see cref="RestRatio.IsResting"/>).
/// </param>
public sealed record ChildInRoom(string Name, int AgeMonths, bool? IsResting = null);

/// <summary>The centre's day: opening hours as local times, and a room's rest period if it has one.</summary>
public sealed record ProgramDay(TimeOnly? OpensAt, TimeOnly? ClosesAt, bool IsOpen24Hours = false);

public sealed record RestPeriod(TimeOnly StartsAt, int Minutes)
{
    public TimeOnly EndsAt => StartsAt.AddMinutes(Minutes);
}

/// <summary>Everything the guard knows about one room at one moment (ratio-spec section 1).</summary>
/// <param name="LicensedCapacity">The room's licensed capacity, which the mixed-age limit is a share of (R8).</param>
/// <param name="LocalTime">The time now in the centre's time zone.</param>
/// <param name="SupervisorCounts">Whether the supervisor counts right now, from <see cref="RatioGuard.SupervisorCounts"/>.</param>
/// <param name="MixedAgeApproval">The Ministry director's approval reference for younger children, if the room has one. In Alberta, the exemption that lets infants join a mixed group.</param>
/// <param name="InfantsAtCentre">How many infants the centre cares for, from <see cref="RatioGuard.InfantsAtCentre"/>.</param>
public sealed record RoomNow(
    string RoomName, AgeGroup AgeGroup, int LicensedCapacity,
    IReadOnlyList<ChildInRoom> Children, IReadOnlyList<AdultInRoom> Adults,
    TimeOnly LocalTime, ProgramDay Day, RestPeriod? RestPeriod = null,
    bool IsOutdoors = false, bool SupervisorCounts = true, string? MixedAgeApproval = null,
    int InfantsAtCentre = 0);

public enum RoomState
{
    Ok,
    AtTheLimit,
    Over,
}

/// <summary>A rule the room breaks, or a note about it, in words with its source.</summary>
/// <param name="Rule">The spec's rule: "R1" to "R9".</param>
/// <param name="IsBreach">True when the rule is broken now; false for a note, such as a volunteer who doesn't count.</param>
public sealed record Finding(string Rule, string Message, string Source, bool IsBreach = true)
{
    /// <summary>The message with its source, as a screen shows it.</summary>
    public string Text => $"{Message} {Words.Of(Source)}";
}

/// <summary>
/// The guard's answer for one room (ratio-spec section 3).
/// </summary>
/// <param name="RuleApplied">The age group whose rule set the ratio: the room's own, or the one its children's ages call for (R8).</param>
/// <param name="MaxGroupSize">The most children in the group, or null where the rules set no maximum.</param>
/// <param name="ReducedUntil">When the reduced ratio ends, while one applies. Null too while it lasts only as long as every child is asleep (<see cref="RestRatio"/>).</param>
public sealed record RoomVerdict(
    RoomState State, AgeGroup RuleApplied, int Children, int CountingStaff, int StaffRequired, int? MaxGroupSize,
    bool IsReduced, TimeOnly? ReducedUntil, IReadOnlyList<Finding> Findings, int QualifiedPresent);


/// <summary>The minimum adults on the whole premises (ratio-spec R6).</summary>
public sealed record PremisesVerdict(RoomState State, int AdultsRequired, int AdultsPresent, Finding? Finding);

/// <summary>
/// The qualified-staff check for one room (ratio-spec R7). A staffing check for the office
/// screens, made on the room's enrolment, not a live alarm.
/// </summary>
public sealed record QualifiedCheck(bool IsMet, int Enrolled, int StaffRequired, int QualifiedRequired, int QualifiedEmployed, Finding? Finding);

/// <summary>Everything the guard knows about one family age group room at one moment (ratio-spec R9).</summary>
public sealed record FamilyGroupNow(
    string RoomName, IReadOnlyList<ChildInRoom> Children, IReadOnlyList<AdultInRoom> Adults, bool SupervisorCounts = true);

/// <summary>The guard's answer for a family age group room (ratio-spec R9).</summary>
public sealed record FamilyGroupVerdict(
    RoomState State, int Children, int Under24Months, int CountingStaff, int StaffRequired,
    int QualifiedRequired, int QualifiedPresent, IReadOnlyList<Finding> Findings);
