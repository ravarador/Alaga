using Alaga.Data.Entities;

namespace Alaga.Ratios;

/// <summary>
/// One age group's rule from the rule pack in force that day, as the guard needs it. The web app
/// fills it from the database's rule pack; the tablet app will fill it from its cached copy.
/// </summary>
/// <param name="Staff">The staff side of the ratio: the 1 in 1:5.</param>
/// <param name="Children">The children side: the 5 in 1:5.</param>
/// <param name="MaxGroupSize">The most children in one group, or null where the rules set no maximum (Alberta's preschool care).</param>
/// <param name="ReducedStaff">The staff side of the lowest reduced ratio, or null when the group is never reduced.</param>
/// <param name="ReducedChildren">The children side of the lowest reduced ratio.</param>
/// <param name="MixedAgePercent">The share of younger children a group may hold with the Ministry director's approval, or null for none.</param>
public sealed record GuardRule(
    AgeGroup AgeGroup, int MinAgeMonths, int MaxAgeMonths,
    int Staff, int Children, int? MaxGroupSize,
    int QualifiedStaff, int QualifiedStaffOf,
    int? ReducedStaff = null, int? ReducedChildren = null, int? MixedAgePercent = null)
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
/// The rules in force for a centre on one day: one per age group, the premises minimums (R6) and
/// the family age group rule (R9), all from the rule pack.
/// </summary>
/// <param name="TwoAdultsFromChildren">Two adults on the premises from this many children who aren't infants: 6.</param>
/// <param name="TwoAdultsFromInfants">
/// Two adults on the premises from this many infants: 4. Null where the rules count every child
/// together, infants too (Alberta: from 7 children of any age).
/// </param>
public sealed record GuardRules(
    IReadOnlyList<GuardRule> Rules,
    int TwoAdultsFromChildren,
    int? TwoAdultsFromInfants,
    FamilyGroupRule? Family = null)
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

    /// <summary>A duty parent standing in for an employee in a co-operative: counts.</summary>
    DutyParent,

    /// <summary>A volunteer: doesn't count, and may never be left alone with children (s. 11).</summary>
    Volunteer,

    /// <summary>A student who isn't an employee: doesn't count, and may never be left alone with children (s. 11).</summary>
    Student,

    /// <summary>A resource consultant: doesn't count (s. 10).</summary>
    ResourceConsultant,
}

public sealed record AdultInRoom(string Name, AdultKind Kind, bool IsQualified = false);

/// <summary>A child in a room, by age in whole months on the day.</summary>
public sealed record ChildInRoom(string Name, int AgeMonths);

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
/// <param name="MixedAgeApproval">The Ministry director's approval reference for younger children, if the room has one.</param>
public sealed record RoomNow(
    string RoomName, AgeGroup AgeGroup, int LicensedCapacity,
    IReadOnlyList<ChildInRoom> Children, IReadOnlyList<AdultInRoom> Adults,
    TimeOnly LocalTime, ProgramDay Day, RestPeriod? RestPeriod = null,
    bool IsOutdoors = false, bool SupervisorCounts = true, string? MixedAgeApproval = null);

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
    public string Text => $"{Message} {Source}";
}

/// <summary>
/// The guard's answer for one room (ratio-spec section 3).
/// </summary>
/// <param name="RuleApplied">The age group whose rule set the ratio: the room's own, or the youngest child's past the mixed-age limit (R8).</param>
/// <param name="MaxGroupSize">The most children in the group, or null where the rules set no maximum.</param>
/// <param name="ReducedUntil">When the reduced-ratio window ends, while one applies.</param>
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
