using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Schedule;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Dashboard;

/// <summary>A room as the ratio history checks it.</summary>
public sealed record HistoryRoom(Guid Id, string Name, AgeGroup AgeGroup, int LicensedCapacity, RestPeriod? RestPeriod);

/// <summary>A staff member as the ratio history counts them.</summary>
public sealed record HistoryAdult(string Name, AdultKind Kind, bool IsQualified);

/// <summary>
/// How a centre's rooms kept to their ratios over a period: of the quarter hours a room had
/// children in it, how many were over its ratio (Milestone 4.3, task 2).
/// </summary>
public sealed record RatioCompliance(int Checked, int Over)
{
    /// <summary>The share of checked quarter hours in ratio, rounded down, so 1 over in 1,000 isn't shown as 100%.</summary>
    public int PercentInRatio => Checked == 0 ? 100 : (int)Math.Floor(100.0 * (Checked - Over) / Checked);

    public string Text => Checked == 0
        ? Words.Of("No children checked in yet")
        : Over == 0
            ? Words.Of("In ratio at all {0} quarter hours", Checked)
            : Words.Of("{0}% in ratio: over at {1} of {2} quarter hours", PercentInRatio, Over, Checked);
}

/// <summary>
/// Replays a centre's attendance (children checked in and moved, staff signed in to rooms) every
/// 15 minutes through its opening hours, and asks the ratio guard about each room that had
/// children in it then, as the classroom tablet does live (ratio-spec R1 to R5 and R8). The
/// supervisor is counted, as neither R4's daily limit nor, in Alberta, whether someone was
/// unexpectedly absent can be told from attendance alone. Where only rest lowers the ratio
/// (Alberta), the naps logged say who was resting. Plain code, so it is tested without a database.
/// </summary>
public static class RatioHistory
{
    public const int StepMinutes = 15;

    public static RatioCompliance Check(
        IEnumerable<DateOnly> days,
        Func<DateOnly, IReadOnlyList<AttendanceRecord>> eventsOn,
        IReadOnlyList<HistoryRoom> rooms,
        IReadOnlyDictionary<Guid, DateOnly> childBirthdays,
        IReadOnlyDictionary<Guid, HistoryAdult> staff,
        ProgramDay programDay,
        TimeZoneInfo zone,
        GuardRules rules,
        DateTimeOffset nowUtc,
        ILookup<Guid, ReportEntryRecord>? naps = null)
    {
        ArgumentNullException.ThrowIfNull(days);
        ArgumentNullException.ThrowIfNull(eventsOn);
        ArgumentNullException.ThrowIfNull(rooms);
        ArgumentNullException.ThrowIfNull(childBirthdays);
        ArgumentNullException.ThrowIfNull(staff);
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(rules);
        var (opens, closes) = ScheduleCheck.Hours(programDay);
        var sizes = rooms.Select(r => (r.AgeGroup, r.LicensedCapacity)).ToList();
        int checkedCount = 0, over = 0;
        foreach (var day in days)
        {
            var events = eventsOn(day);
            if (events.Count == 0)
            {
                continue;
            }
            var infantsAtCentre = RatioGuard.InfantsAtCentre(sizes, childBirthdays.Values.Select(b => ClassroomState.AgeInMonths(b, day)), rules);
            var restSince = rooms.ToDictionary(r => r.Id, r => r.RestPeriod is { } rest ? Utc(day.ToDateTime(rest.StartsAt), zone) : (DateTimeOffset?)null);
            foreach (var local in Steps(opens, closes))
            {
                var wall = day.ToDateTime(local);
                if (zone.IsInvalidTime(wall))
                {
                    continue; // The hour skipped when clocks go forward.
                }
                var atUtc = Utc(wall, zone);
                if (atUtc > nowUtc)
                {
                    break;
                }
                // An undo is a correction: it takes back its event even at times before it was made.
                var presence = AttendanceReplay.Replay(events.Where(e => e.OccurredAtUtc <= atUtc || e.Kind == AttendanceKind.Undone));
                foreach (var room in rooms)
                {
                    var children = presence.ChildrenIn(room.Id)
                        .Where(childBirthdays.ContainsKey)
                        .Select(c => new ChildInRoom(
                            "", ClassroomState.AgeInMonths(childBirthdays[c], day),
                            naps is null ? null : RestRatio.IsResting(naps[c], atUtc, restSince[room.Id])))
                        .ToList();
                    if (children.Count == 0)
                    {
                        continue;
                    }
                    var adults = presence.StaffIn(room.Id)
                        .Where(staff.ContainsKey)
                        .Select(s => new AdultInRoom(staff[s].Name, staff[s].Kind, staff[s].IsQualified))
                        .ToList();
                    var verdict = RatioGuard.Check(
                        new RoomNow(
                            room.Name, room.AgeGroup, room.LicensedCapacity, children, adults, local, programDay, room.RestPeriod,
                            InfantsAtCentre: infantsAtCentre),
                        rules);
                    checkedCount++;
                    if (verdict.State == RoomState.Over)
                    {
                        over++;
                    }
                }
            }
        }
        return new RatioCompliance(checkedCount, over);
    }

    /// <summary>The instant of a local time; one skipped when clocks go forward is an hour later.</summary>
    private static DateTimeOffset Utc(DateTime local, TimeZoneInfo zone) =>
        new(TimeZoneInfo.ConvertTimeToUtc(zone.IsInvalidTime(local) ? local.AddHours(1) : local, zone), TimeSpan.Zero);

    /// <summary>Every quarter hour from opening until before closing.</summary>
    public static IEnumerable<TimeOnly> Steps(TimeOnly opens, TimeOnly closes)
    {
        for (var minutes = opens.Hour * 60 + opens.Minute; minutes < closes.Hour * 60 + closes.Minute; minutes += StepMinutes)
        {
            yield return new TimeOnly(minutes / 60, minutes % 60);
        }
    }
}
