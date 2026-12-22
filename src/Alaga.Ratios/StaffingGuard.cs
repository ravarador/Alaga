using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios.Localization;

namespace Alaga.Ratios;

/// <summary>A person on duty at a centre, for the rules about who has to be there.</summary>
/// <param name="Kind">What they are for counting, or null for other staff, such as a cook.</param>
/// <param name="IsQualified">Whether they count toward the share of qualified staff: in Alberta, Level 2 or higher.</param>
/// <param name="IsAdult">Whether they are 18 or older that day.</param>
/// <param name="HasFirstAid">Whether a first aid certificate of theirs is on file and still valid that day.</param>
/// <param name="Supervises">Whether they are the program supervisor, or are designated to take that person's place.</param>
public sealed record PersonOnDuty(
    AdultKind? Kind, bool IsQualified = false, bool IsAdult = true, bool HasFirstAid = false, bool Supervises = false);

/// <summary>One of those rules at one moment.</summary>
/// <param name="Have">How many on duty meet it.</param>
/// <param name="Needed">How many have to.</param>
/// <param name="Finding">What is missing, or null when enough do.</param>
public sealed record StaffingVerdict(int Have, int Needed, Finding? Finding);

/// <summary>
/// Who has to be on duty while children are there, beyond the ratios (Alberta plan, task 7;
/// docs/design/ratio-spec-alberta.md, A7). From Schedule 1 of Alberta's Early Learning and Child Care
/// Regulation (Alta. Reg. 143/2008), read Dec 22, 2026 in a copy current to September 30, 2025 and
/// still to be compared with the King's Printer's (docs/STATUS.md), and the province's Child Care
/// Licensing Handbook (September 2025), which agrees where it covers them. "On duty" is being
/// immediately available on the premises (the handbook). Only a rule pack with
/// <see cref="GuardRules.OnDutyRules"/> has these; for any other, each answer is null.
/// </summary>
public static class StaffingGuard
{
    /// <summary>
    /// How many of this many staff have to be qualified: "at least one in every 3", rounded up, so 4
    /// staff need 2. The regulation doesn't say how to round; one of four would be fewer than one in
    /// three (an interpretation for the director, ratio-spec-alberta section 3).
    /// </summary>
    public static int QualifiedNeeded(int staff, GuardRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentOutOfRangeException.ThrowIfNegative(staff);
        return (staff * rule.QualifiedStaff + rule.QualifiedStaffOf - 1) / rule.QualifiedStaffOf;
    }

    /// <summary>
    /// The share of a program's staff at Level 2 or higher: one in three in day care from 8:30 AM to
    /// 4:30 PM (s. 30(a)), one in four in out-of-school care (s. 30.1(a)) and in preschool care
    /// (s. 30.2(1)(a)) at all times. Null outside those hours, or with nobody to count.
    /// </summary>
    /// <param name="counting">The people in the program's rooms who count toward their ratios (<see cref="RatioGuard.Counts"/>).</param>
    public static StaffingVerdict? QualifiedShare(CareProgram program, IEnumerable<PersonOnDuty> counting, TimeOnly localTime, GuardRules rules)
    {
        ArgumentNullException.ThrowIfNull(counting);
        ArgumentNullException.ThrowIfNull(rules);
        if (!rules.OnDutyRules || rules.Rules.FirstOrDefault(r => AgeGroups.ProgramOf(r.AgeGroup) == program) is not { } rule
            || localTime < rule.QualifiedFrom || localTime >= rule.QualifiedUntil)
        {
            return null;
        }
        // Day care and out-of-school care speak of primary staff members, preschool care of staff
        // members: a parent volunteer who counts toward its ratio is neither.
        var staff = counting.Where(p => p.Kind != AdultKind.DutyParent).ToList();
        if (staff.Count == 0)
        {
            return null;
        }
        var have = staff.Count(p => p.IsQualified);
        var needed = QualifiedNeeded(staff.Count, rule);
        if (have >= needed)
        {
            return new StaffingVerdict(have, needed, null);
        }
        var name = AgeGroupNames.Program(program);
        var message = rule is { QualifiedFrom: { } from, QualifiedUntil: { } until }
            ? Words.Of("{0} has {1} of its {2} staff on duty at Level 2 or higher, and needs {3} (one in {4}, from {5} to {6}).",
                name, have, staff.Count, needed, rule.QualifiedStaffOf, Dates.Format(from, "h:mm tt"), Dates.Format(until, "h:mm tt"))
            : Words.Of("{0} has {1} of its {2} staff on duty at Level 2 or higher, and needs {3} (one in {4}).", name, have, staff.Count, needed, rule.QualifiedStaffOf);
        return new StaffingVerdict(have, needed, new Finding("R7", message, RatioSources.For(rules.Province, program).Qualified));
    }

    /// <summary>
    /// The program supervisor, or a staff member designated to take their place, is on duty whenever
    /// children in day care or out-of-school care are on the premises (s. 26(1) to (4)). Nothing is
    /// said about preschool care. Null when no such children are there.
    /// </summary>
    /// <param name="programsHere">The programs with children on the premises now.</param>
    public static StaffingVerdict? Supervisor(IEnumerable<CareProgram> programsHere, IEnumerable<PersonOnDuty> onDuty, GuardRules rules)
    {
        ArgumentNullException.ThrowIfNull(programsHere);
        ArgumentNullException.ThrowIfNull(onDuty);
        ArgumentNullException.ThrowIfNull(rules);
        if (!rules.OnDutyRules || !programsHere.Any(p => p is CareProgram.DayCare or CareProgram.OutOfSchoolCare))
        {
            return null;
        }
        var have = onDuty.Count(p => p.Supervises);
        return new StaffingVerdict(have, 1, have > 0 ? null : new Finding(
            "R10",
            Words.Of("Neither the program supervisor nor anyone designated to take their place is on duty."),
            RatioSources.For(rules.Province).OnDutySupervisor));
    }

    /// <summary>At least one staff member with first aid is on duty at all times (s. 25(3)). Null while no child is there.</summary>
    public static StaffingVerdict? FirstAid(int childrenHere, IEnumerable<PersonOnDuty> onDuty, GuardRules rules)
    {
        ArgumentNullException.ThrowIfNull(onDuty);
        ArgumentNullException.ThrowIfNull(rules);
        if (!rules.OnDutyRules || childrenHere <= 0)
        {
            return null;
        }
        var have = onDuty.Count(p => p.HasFirstAid && IsStaff(p.Kind));
        return new StaffingVerdict(have, 1, have > 0 ? null : new Finding(
            "R10",
            Words.Of("No staff member with a valid first aid certificate on file is on duty."),
            RatioSources.For(rules.Province).OnDutyFirstAid));
    }

    /// <summary>
    /// Anyone under 18, staff or volunteer, is supervised by an adult who is a primary staff member or
    /// the program supervisor and holds Level 2 or higher (s. 25(1.1)), each of whom supervises no more
    /// than one at a time (s. 25(1.2)). Null while nobody under 18 is on duty with children there.
    /// </summary>
    public static StaffingVerdict? UnderEighteen(int childrenHere, IEnumerable<PersonOnDuty> onDuty, GuardRules rules)
    {
        ArgumentNullException.ThrowIfNull(onDuty);
        ArgumentNullException.ThrowIfNull(rules);
        var people = onDuty.ToList();
        // Other staff, such as a cook, aren't with the children.
        var young = people.Count(p => !p.IsAdult && p.Kind is not null);
        if (!rules.OnDutyRules || childrenHere <= 0 || young == 0)
        {
            return null;
        }
        var have = people.Count(p => p is { IsAdult: true, IsQualified: true, Kind: AdultKind.Employee or AdultKind.Supervisor or AdultKind.EmployeeStudent });
        return new StaffingVerdict(have, young, have >= young ? null : new Finding(
            "R11",
            young == 1
                ? Words.Of("Someone under 18 is on duty, and no adult at Level 2 or higher to supervise them.")
                : Words.Of("{0} people under 18 are on duty, and each needs their own adult at Level 2 or higher to supervise them: {1} on duty.", young, have),
            RatioSources.For(rules.Province).UnderEighteen));
    }

    /// <summary>Staff of any kind, but not volunteers, students who aren't employees or visiting consultants.</summary>
    internal static bool IsStaff(AdultKind? kind) =>
        kind is null or AdultKind.Employee or AdultKind.Supervisor or AdultKind.EmployeeStudent;
}
