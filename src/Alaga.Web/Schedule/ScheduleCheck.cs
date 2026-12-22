using System.Globalization;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared.Classroom;
using Alaga.Web.Children;

namespace Alaga.Web.Schedule;

/// <summary>A room, for the schedule's ratio check.</summary>
public sealed record CheckRoom(Guid Id, string Name, AgeGroup AgeGroup, int LicensedCapacity, RestPeriod? RestPeriod);

/// <summary>A child expected at the centre, for the schedule's ratio check: their room, age and usual week.</summary>
public sealed record CheckChild(string Name, Guid? RoomId, DateOnly DateOfBirth, DateOnly? StartDate, IReadOnlyList<UsualWeekRow> Weeks);

/// <summary>A planned shift, for the schedule's ratio check, with what the staff member is for counting.</summary>
public sealed record CheckShift(string Name, StaffKind Kind, bool IsQualified, Guid? RoomId, DateOnly Day, TimeOnly StartsAt, TimeOnly EndsAt);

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

/// <summary>A day of the schedule, checked: each room's hours and the whole centre's (the minimum adults on the premises).</summary>
public sealed record DayCheck(DateOnly Day, IReadOnlyList<RoomDayCheck> Rooms, IReadOnlyList<HourCheck> Premises)
{
    public bool Breaks => Rooms.Any(r => r.Hours.Any(h => h.Breaks)) || Premises.Any(h => h.Breaks);
}

/// <summary>
/// The schedule's ratio check (Milestone 3.4, task 3): for each room and each hour of the opening
/// hours, the children expected from their usual weeks (task 1) against the staff scheduled in the
/// room who count toward its ratio (task 2), with the live ratio guard's rules (ratio-spec R1 to
/// R5 and R8; <see cref="RatioGuard.Check"/>), and the minimum adults on the premises (R6) from
/// everyone on shift who counts as one, in a room or not. Each hour is checked every 15 minutes, so a
/// shift ending at 3:30 shows in the 3 PM hour. Breaks aren't placed in the day, so a person on
/// break still counts: covering breaks is the centre's to plan. A plan can't know who will nap
/// when, so in Alberta it goes by the rooms' rest periods alone.
/// </summary>
public static class ScheduleCheck
{
    /// <summary>How often within an hour the check looks.</summary>
    public const int StepMinutes = 15;

    public static DayCheck Check(
        DateOnly day, ProgramDay programDay, IReadOnlyList<CheckRoom> rooms, IReadOnlyList<CheckChild> children,
        IReadOnlyList<CheckShift> shifts, GuardRules rules)
    {
        ArgumentNullException.ThrowIfNull(programDay);
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(children);
        ArgumentNullException.ThrowIfNull(shifts);
        ArgumentNullException.ThrowIfNull(rules);
        var (opens, closes) = Hours(programDay);
        var expected = children
            .Where(c => c.StartDate is null || c.StartDate <= day)
            .Select(c => (Child: c, Week: UsualWeekRules.InForce(c.Weeks, day)))
            .Where(x => x.Week is not null)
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
                        .Where(x => x.Child.RoomId == room.Id && UsualWeekRules.ExpectedAt(x.Week!, day, at))
                        .Select(x => new ChildInRoom(x.Child.Name, ClassroomState.AgeInMonths(x.Child.DateOfBirth, day)))
                        .ToList();
                    var adults = today
                        .Where(s => s.RoomId == room.Id && s.StartsAt <= at && at < s.EndsAt && s.Kind != StaffKind.Other)
                        .Select(s => new AdultInRoom(s.Name, Alaga.Web.Classroom.ServerClassroomStore.AdultKindOf(s.Kind), s.IsQualified))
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
                var present = expected.Where(x => x.Child.RoomId is not null && UsualWeekRules.ExpectedAt(x.Week!, day, at)).ToList();
                var infants = present.Count(x => infantRooms.Contains(x.Child.RoomId!.Value));
                var parentsCount = present.All(x => parentRooms.Contains(x.Child.RoomId!.Value));
                var adults = today.Count(s => s.StartsAt <= at && at < s.EndsAt
                    && RatioGuard.CountsOnPremises(s.Kind == StaffKind.Other ? null : Alaga.Web.Classroom.ServerClassroomStore.AdultKindOf(s.Kind), parentsCount, rules));
                var verdict = RatioGuard.CheckPremises(infants, present.Count - infants, adults, rules);
                most = (Math.Max(most.Children, present.Count), Math.Min(most.Adults, adults), Math.Max(most.Required, verdict.AdultsRequired));
                if (problem is null && verdict.Finding is { } finding)
                {
                    problem = Words.Of("At {0}: {1}", ScheduleRules.Time(at), Scheduled(finding.Message));
                }
            }
            premises.Add(new HourCheck(from, to, most.Children, most.Adults == int.MaxValue ? 0 : most.Adults, most.Required, problem));
        }
        return new DayCheck(day, roomChecks, premises);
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
            .Replace("présents en salle :", "prévus à l'horaire :", StringComparison.Ordinal)
            .Replace(" est là.", " est prévu à l'horaire.", StringComparison.Ordinal)
            .Replace(" sont présents.", " sont prévus à l'horaire.", StringComparison.Ordinal);
}
