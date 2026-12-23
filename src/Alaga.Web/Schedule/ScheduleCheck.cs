using System.Globalization;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared.Classroom;
using Alaga.Web.Children;

namespace Alaga.Web.Schedule;

/// <summary>A room, for the schedule's ratio check.</summary>
public sealed record CheckRoom(Guid Id, string Name, AgeGroup AgeGroup, int LicensedCapacity, RestPeriod? RestPeriod);

/// <summary>
/// A child expected at the centre, for the schedule's ratio check: their room, age and usual week, and
/// the days their family said they're away, when they aren't expected.
/// </summary>
public sealed record CheckChild(
    string Name, Guid? RoomId, DateOnly DateOfBirth, DateOnly? StartDate, IReadOnlyList<UsualWeekRow> Weeks, IReadOnlySet<DateOnly>? Away = null)
{
    /// <summary>The days, of some, they would come but for their family saying they're away.</summary>
    public IReadOnlyList<DateOnly> AwayOn(IEnumerable<DateOnly> days, CentreCalendar? calendar = null) =>
        [.. days.Where(d => Away?.Contains(d) == true && TimesOn(d, calendar) is not null)];

    /// <summary>When they come on a day, whatever their family said: null when their usual week or the centre's calendar has them away, or it isn't known.</summary>
    internal ScheduleDay? TimesOn(DateOnly day, CentreCalendar? calendar) =>
        !(StartDate > day) && UsualWeekRules.InForce(Weeks, day) is { } week ? UsualWeekRules.On(week, day, calendar ?? CentreCalendar.Empty, RoomId) : null;
}

/// <summary>
/// A planned shift, for the schedule's ratio check, with what the staff member is for counting and,
/// where the rules ask who is on duty (Alberta), whether they are an adult that day, hold a valid first
/// aid certificate then, and are the supervisor or take their place (<see cref="PersonOnDuty"/>).
/// </summary>
public sealed record CheckShift(
    string Name, StaffKind Kind, bool IsQualified, Guid? RoomId, DateOnly Day, TimeOnly StartsAt, TimeOnly EndsAt,
    bool IsAdult = true, bool HasFirstAid = false, bool Supervises = false)
{
    /// <summary>What they are for counting, or null for other staff, such as a cook.</summary>
    public AdultKind? CountsAs => Kind == StaffKind.Other ? null : Alaga.Web.Classroom.ServerClassroomStore.AdultKindOf(Kind);

    public bool Covers(DateOnly day, TimeOnly at) => Day == day && StartsAt <= at && at < EndsAt;

    public PersonOnDuty OnDuty => new(CountsAs, IsQualified, IsAdult, HasFirstAid, Supervises);
}

/// <summary>
/// One hour of a room on a day: the most children expected in it, the fewest staff scheduled who
/// count, the staff the ratio needs then, and, when the ratio or group size breaks at some point in
/// the hour, why.
/// </summary>
public sealed record HourCheck(TimeOnly From, TimeOnly To, int Children, int CountingStaff, int StaffRequired, string? Problem)
{
    public bool Breaks => Problem is not null;

    /// <summary>"7 AM", "12 PM".</summary>
    public string Label => Dates.Format(From, "h tt");
}

/// <summary>A room's hours on a day.</summary>
public sealed record RoomDayCheck(Guid RoomId, string RoomName, IReadOnlyList<HourCheck> Hours);

/// <summary>
/// One of the rules about who has to be on duty (<see cref="StaffingGuard"/>), hour by hour. An hour
/// the rule doesn't apply to, with no children expected for example, is null.
/// </summary>
public sealed record StaffingDayCheck(string Name, IReadOnlyList<StaffingHour?> Hours);

/// <summary>An hour of such a rule, at the point in it that comes closest to breaking it: how many scheduled meet the rule, how many must, and why it breaks.</summary>
public sealed record StaffingHour(int Have, int Needed, Finding? Finding)
{
    public bool Breaks => Finding is not null;
}

/// <summary>A stretch of a day when someone who has to be on duty isn't scheduled.</summary>
public sealed record StaffingGap(TimeOnly From, TimeOnly To, string Problem);

/// <summary>
/// A day of the schedule, checked: each room's hours and the whole centre's (the minimum adults on the
/// premises), and, where the rules have them (Alberta), who has to be on duty.
/// </summary>
public sealed record DayCheck(DateOnly Day, IReadOnlyList<RoomDayCheck> Rooms, IReadOnlyList<HourCheck> Premises, IReadOnlyList<StaffingDayCheck> Staffing)
{
    public bool Breaks => Rooms.Any(r => r.Hours.Any(h => h.Breaks)) || Premises.Any(h => h.Breaks) || Staffing.Any(s => s.Hours.Any(h => h is { Breaks: true }));

    /// <summary>The hours someone is missing, one after the other with the same problem as one stretch, in the order of the day.</summary>
    public IReadOnlyList<StaffingGap> StaffingGaps
    {
        get
        {
            var gaps = new List<StaffingGap>();
            foreach (var rule in Staffing)
            {
                StaffingGap? open = null;
                for (var i = 0; i < rule.Hours.Count; i++)
                {
                    var problem = rule.Hours[i]?.Finding?.Text;
                    if (open is not null && problem == open.Problem)
                    {
                        open = open with { To = Premises[i].To };
                        continue;
                    }
                    if (open is not null)
                    {
                        gaps.Add(open);
                    }
                    open = problem is null ? null : new StaffingGap(Premises[i].From, Premises[i].To, problem);
                }
                if (open is not null)
                {
                    gaps.Add(open);
                }
            }
            return gaps.OrderBy(g => g.From).ToList();
        }
    }
}

/// <summary>
/// The schedule's ratio check (Milestone 3.4, task 3): for each room and each hour of the opening
/// hours, the children expected from their usual weeks (task 1) against the staff scheduled in the
/// room who count toward its ratio (task 2), with the live ratio guard's rules (ratio-spec R1 to
/// R5 and R8; <see cref="RatioGuard.Check"/>), and the minimum adults on the premises (R6) from
/// everyone on shift who counts as one, in a room or not. Each hour is checked every 15 minutes, so a
/// shift ending at 3:30 shows in the 3 PM hour. Breaks aren't placed in the day, so a person on
/// break still counts: covering breaks is the centre's to plan. A plan can't know who will nap
/// when, so in Alberta it goes by the rooms' rest periods alone. Alberta also has rules about who
/// is on duty (<see cref="StaffingGuard"/>): everyone on shift is, in a room or not.
/// </summary>
public static class ScheduleCheck
{
    /// <summary>How often within an hour the check looks.</summary>
    public const int StepMinutes = 15;

    /// <param name="calendar">The centre's closed days, early closings and days without school, which change when children come (gaps in the plan, task 7).</param>
    public static DayCheck Check(
        DateOnly day, ProgramDay programDay, IReadOnlyList<CheckRoom> rooms, IReadOnlyList<CheckChild> children,
        IReadOnlyList<CheckShift> shifts, GuardRules rules, CentreCalendar? calendar = null)
    {
        ArgumentNullException.ThrowIfNull(programDay);
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(children);
        ArgumentNullException.ThrowIfNull(shifts);
        ArgumentNullException.ThrowIfNull(rules);
        var (opens, closes) = Hours(programDay);
        var expected = children
            .Where(c => c.Away?.Contains(day) != true)
            .Select(c => (Child: c, Times: c.TimesOn(day, calendar)))
            .Where(x => x.Times is not null)
            .ToList();
        var today = shifts.Where(s => s.Day == day).ToList();
        var sizes = rooms.Select(r => (r.AgeGroup, r.LicensedCapacity)).ToList();
        var infantsAtCentre = RatioGuard.InfantsAtCentre(
            sizes, children.Where(c => c.StartDate is null || c.StartDate <= day).Select(c => ClassroomState.AgeInMonths(c.DateOfBirth, day)), rules);

        var roomChecks = new List<RoomDayCheck>();
        foreach (var room in rooms)
        {
            // R4: whether the supervisor may count at all, from the centre's rooms (ratio-spec R4).
            var supervisorCounts = RatioGuard.FullTimeStaffNeeded(room.AgeGroup, sizes, rules) < rules.SupervisorHalfDayBelow;
            var hours = new List<HourCheck>();
            foreach (var (from, to) in Windows(opens, closes))
            {
                HourCheck? worst = null;
                (int Children, int Staff, int Required) most = (0, int.MaxValue, 0);
                foreach (var at in Points(from, to))
                {
                    var here = expected
                        .Where(x => x.Child.RoomId == room.Id && UsualWeekRules.ExpectedAt(x.Times, at))
                        .Select(x => new ChildInRoom(x.Child.Name, ClassroomState.AgeInMonths(x.Child.DateOfBirth, day)))
                        .ToList();
                    var adults = today
                        .Where(s => s.RoomId == room.Id && s.Covers(day, at) && s.CountsAs is not null)
                        .Select(s => new AdultInRoom(s.Name, s.CountsAs!.Value, s.IsQualified))
                        .ToList();
                    var verdict = RatioGuard.Check(
                        new RoomNow(
                            room.Name, room.AgeGroup, room.LicensedCapacity, here, adults, at, programDay, room.RestPeriod,
                            SupervisorCounts: supervisorCounts, InfantsAtCentre: infantsAtCentre),
                        rules);
                    most = (Math.Max(most.Children, verdict.Children), Math.Min(most.Staff, verdict.CountingStaff), Math.Max(most.Required, verdict.StaffRequired));
                    if (worst is null && verdict.State == RoomState.Over && here.Count > 0)
                    {
                        var breach = verdict.Findings.First(f => f.IsBreach);
                        worst = new HourCheck(from, to, 0, 0, 0, Words.Of("At {0}: {1}", ScheduleRules.Time(at), Scheduled(breach.Message)));
                    }
                }
                hours.Add(new HourCheck(from, to, most.Children, most.Staff == int.MaxValue ? 0 : most.Staff, most.Required, worst?.Problem));
            }
            roomChecks.Add(new RoomDayCheck(room.Id, room.Name, hours));
        }

        var premises = new List<HourCheck>();
        var infantRooms = rooms.Where(r => AgeGroups.IsInfant(r.AgeGroup)).Select(r => r.Id).ToHashSet();
        var parentRooms = rooms.Where(r => rules.For(r.AgeGroup).ParentVolunteersCount).Select(r => r.Id).ToHashSet();
        foreach (var (from, to) in Windows(opens, closes))
        {
            string? problem = null;
            (int Children, int Adults, int Required) most = (0, int.MaxValue, 0);
            foreach (var at in Points(from, to))
            {
                var present = expected.Where(x => x.Child.RoomId is not null && UsualWeekRules.ExpectedAt(x.Times, at)).ToList();
                var infants = present.Count(x => infantRooms.Contains(x.Child.RoomId!.Value));
                var parentsCount = present.All(x => parentRooms.Contains(x.Child.RoomId!.Value));
                var adults = RatioGuard.AdultsOnPremises(today.Where(s => s.Covers(day, at)).Select(s => (s.CountsAs, s.IsAdult)), parentsCount, rules);
                var verdict = RatioGuard.CheckPremises(infants, present.Count - infants, adults, rules);
                most = (Math.Max(most.Children, present.Count), Math.Min(most.Adults, adults), Math.Max(most.Required, verdict.AdultsRequired));
                if (problem is null && verdict.Finding is { } finding)
                {
                    problem = Words.Of("At {0}: {1}", ScheduleRules.Time(at), Scheduled(finding.Message));
                }
            }
            premises.Add(new HourCheck(from, to, most.Children, most.Adults == int.MaxValue ? 0 : most.Adults, most.Required, problem));
        }
        return new DayCheck(day, roomChecks, premises, rules.OnDutyRules ? Staffing(day, opens, closes, rooms, expected, today, rules) : []);
    }

    /// <summary>
    /// The rules about who has to be on duty: the share of qualified staff in each program the rooms
    /// run, the supervisor or someone in their place, someone with first aid, and an adult for
    /// each person under 18 when anyone that young has a shift.
    /// </summary>
    private static List<StaffingDayCheck> Staffing(
        DateOnly day, TimeOnly opens, TimeOnly closes, IReadOnlyList<CheckRoom> rooms,
        IReadOnlyList<(CheckChild Child, ScheduleDay? Times)> expected, IReadOnlyList<CheckShift> today, GuardRules rules)
    {
        var programOf = rooms.ToDictionary(r => r.Id, r => AgeGroups.ProgramOf(r.AgeGroup));
        var ruleOf = rooms.ToDictionary(r => r.Id, r => rules.For(r.AgeGroup));
        var sizes = rooms.Select(r => (r.AgeGroup, r.LicensedCapacity)).ToList();
        // R4 again: whether the supervisor counts toward a room's ratio, so is one of its program's staff.
        var supervisorCounts = rooms.ToDictionary(r => r.Id,
            r => ruleOf[r.Id].SupervisorAlwaysCounts || RatioGuard.FullTimeStaffNeeded(r.AgeGroup, sizes, rules) < rules.SupervisorHalfDayBelow);
        var programs = programOf.Values.OfType<CareProgram>().Distinct().Order().ToList();

        // Everyone at the centre at a moment: the children expected, by program, and the people on shift.
        (Dictionary<CareProgram, int> Children, List<CheckShift> Shifts) Now(TimeOnly at) =>
            (expected
                .Where(x => x.Child.RoomId is { } room && programOf.GetValueOrDefault(room) is not null && UsualWeekRules.ExpectedAt(x.Times, at))
                .GroupBy(x => programOf[x.Child.RoomId!.Value]!.Value)
                .ToDictionary(g => g.Key, g => g.Count()),
             today.Where(s => s.Covers(day, at)).ToList());

        StaffingVerdict? Share(CareProgram program, (Dictionary<CareProgram, int> Children, List<CheckShift> Shifts) now, TimeOnly at) =>
            now.Children.ContainsKey(program)
                ? StaffingGuard.QualifiedShare(
                    program,
                    now.Shifts
                        .Where(s => s.RoomId is { } room && programOf.GetValueOrDefault(room) == program && s.CountsAs is { } kind
                            && RatioGuard.Counts(kind, supervisorCounts[room], ruleOf[room].ParentVolunteersCount))
                        .Select(s => s.OnDuty),
                    at, rules)
                : null;

        StaffingDayCheck Row(string name, Func<(Dictionary<CareProgram, int> Children, List<CheckShift> Shifts), TimeOnly, StaffingVerdict?> check) =>
            new(name, Windows(opens, closes)
                .Select(w => Points(w.From, w.To)
                    .Select(at => check(Now(at), at))
                    .OfType<StaffingVerdict>()
                    .OrderBy(v => v.Have - v.Needed)
                    .Select(v => new StaffingHour(v.Have, v.Needed, v.Finding))
                    .FirstOrDefault())
                .ToList());

        var checks = programs
            .Select(program => Row(Words.Of("{0}: Level 2 or higher", AgeGroupNames.Program(program)), (now, at) => Share(program, now, at)))
            .ToList();
        if (programs.Any(p => p is CareProgram.DayCare or CareProgram.OutOfSchoolCare))
        {
            checks.Add(Row(Words.Of("Supervisor, or someone in their place"), (now, _) => StaffingGuard.Supervisor(now.Children.Keys, now.Shifts.Select(s => s.OnDuty), rules)));
        }
        checks.Add(Row(Words.Of("First aid"), (now, _) => StaffingGuard.FirstAid(now.Children.Values.Sum(), now.Shifts.Select(s => s.OnDuty), rules)));
        if (today.Any(s => !s.IsAdult))
        {
            checks.Add(Row(Words.Of("An adult at Level 2 or higher for each person under 18"), (now, _) => StaffingGuard.UnderEighteen(now.Children.Values.Sum(), now.Shifts.Select(s => s.OnDuty), rules)));
        }
        return checks;
    }

    /// <summary>The hours checked: the opening hours, or 7 AM to 6 PM for a centre with none set, or the whole day when open 24 hours.</summary>
    public static (TimeOnly Opens, TimeOnly Closes) Hours(ProgramDay programDay)
    {
        ArgumentNullException.ThrowIfNull(programDay);
        if (programDay.IsOpen24Hours)
        {
            return (TimeOnly.MinValue, TimeOnly.MaxValue);
        }
        return programDay is { OpensAt: { } opens, ClosesAt: { } closes } && opens < closes
            ? (opens, closes)
            : (new TimeOnly(7, 0), new TimeOnly(18, 0));
    }

    /// <summary>The hours from opening to closing: 7:00 to 8:00, …, the last one ending at closing.</summary>
    public static IReadOnlyList<(TimeOnly From, TimeOnly To)> Windows(TimeOnly opens, TimeOnly closes)
    {
        var windows = new List<(TimeOnly, TimeOnly)>();
        var from = opens;
        while (from < closes && windows.Count < 24)
        {
            var next = from.AddHours(1);
            // Past midnight (a centre open 24 hours), the last hour ends at the end of the day.
            var to = next <= from || next > closes ? closes : next;
            windows.Add((from, to));
            if (to == closes)
            {
                break;
            }
            from = to;
        }
        return windows;
    }

    /// <summary>The moments checked in an hour: every 15 minutes from its start.</summary>
    private static IEnumerable<TimeOnly> Points(TimeOnly from, TimeOnly to)
    {
        var minutes = (int)Math.Ceiling((to - from).TotalMinutes);
        for (var offset = 0; offset < minutes; offset += StepMinutes)
        {
            yield return from.AddMinutes(offset);
        }
    }

    /// <summary>The guard speaks of who is signed in; the schedule, of who is scheduled.</summary>
    // The ratio guard's findings speak of people signed in or here now; the schedule says
    // scheduled. In French the same endings are "présents en salle : 2.", "1 est là." and
    // "2 sont présents." (Milestone 4.4); a unit test reads a schedule check in each language.
    private static string Scheduled(string message) =>
        message.Replace(" signed in.", " scheduled.", StringComparison.Ordinal)
            .Replace(" is here.", " is scheduled.", StringComparison.Ordinal)
            .Replace(" are here.", " are scheduled.", StringComparison.Ordinal)
            .Replace("présents en salle\u00a0:", "prévus à l'horaire\u00a0:", StringComparison.Ordinal)
            .Replace(" est là.", " est prévu à l'horaire.", StringComparison.Ordinal)
            .Replace(" sont présents.", " sont prévus à l'horaire.", StringComparison.Ordinal);
}
