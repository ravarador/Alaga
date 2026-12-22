using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared.Classroom;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Messages;
using Alaga.Web.Reports;
using Alaga.Web.Schedule;
using Alaga.Web.Staff;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Attendance;

/// <summary>Where a child is on the day, as the office sees it.</summary>
public enum Whereabouts
{
    /// <summary>In a room now.</summary>
    Here,

    /// <summary>Expected and not here: the time they usually arrive has come, or isn't recorded.</summary>
    NotHereYet,

    /// <summary>Expected later in the day, by their usual week.</summary>
    DueLater,

    Absent,

    GoneHome,
}

/// <summary>A child who came today or was expected to.</summary>
/// <param name="RoomId">The room they are in, for a child who is here.</param>
/// <param name="SinceUtc">When they came in to that room, were marked absent or went home.</param>
/// <param name="DueAt">The local time they usually arrive, for one who isn't here and has a usual week.</param>
public sealed record ChildToday(Guid Id, string Name, Whereabouts Where, Guid? RoomId = null, DateTimeOffset? SinceUtc = null, TimeOnly? DueAt = null);

/// <summary>A staff member signed in to a room, and whether they count toward its ratio now.</summary>
public sealed record StaffToday(string Name, bool Counts);

/// <summary>A room now: its ratio as the classroom tablet shows it, and who is in it.</summary>
/// <param name="Rule">The rule it goes by, in words (<see cref="RatioWords.Rule"/>).</param>
/// <param name="RoomFor">How many more children could come in with the staff there now (<see cref="ClassroomState.RoomFor"/>).</param>
/// <param name="Here">The children in the room now.</param>
/// <param name="Others">Its own children who aren't in it: absent, gone home, still to come, or in another room.</param>
public sealed record RoomToday(
    Guid Id, string Name, RoomVerdict Verdict, string Rule, int RoomFor,
    IReadOnlyList<ChildToday> Here, IReadOnlyList<ChildToday> Others, IReadOnlyList<StaffToday> Staff)
{
    public bool IsEmpty => Here.Count == 0 && Staff.Count == 0;

    /// <summary>The room's state in a few words: "Within ratio, room for 2 more".</summary>
    public string State => Verdict.State switch
    {
        RoomState.Over => Words.Of("Over ratio"),
        _ when IsEmpty => Words.Of("Nobody here now"),
        RoomState.AtTheLimit => Words.Of("At the limit"),
        _ when RoomFor > 0 => Words.Of("Within ratio, room for {0} more", RoomFor),
        _ => Words.Of("Within ratio, no room for another child"),
    };
}

/// <summary>Something that happened today, for the list of the latest.</summary>
public sealed record AttendanceLine(DateTimeOffset AtUtc, AttendanceKind Kind, string Who, string? Room)
{
    public string Text => RatioWords.Event(Kind, Who, Room) ?? "";
}

/// <summary>A child whose family wrote messages nobody at the centre has opened.</summary>
public sealed record UnreadFrom(Guid ChildId, string ChildName, int Count);

/// <summary>
/// A centre's day so far, as its owner, regional manager or director sees it from the office: every
/// room's ratio now, who is here and who isn't, and what happened last. Worked out from the same day
/// and by the same guard as the classroom tablet's screen (<see cref="ClassroomState"/>).
/// </summary>
/// <param name="AsOfUtc">When this was read.</param>
/// <param name="Children">Each child who came today or was expected to, once.</param>
/// <param name="CentreFindings">What the centre breaks as a whole now: too few adults in the building, or too small a share of certified staff.</param>
/// <param name="NotInARoom">Staff on the clock who aren't signed in to a room: who could go to one.</param>
/// <param name="Latest">The last things that happened, the newest first.</param>
/// <param name="ReportEntries">How many entries the day's reports hold, corrections counted once.</param>
public sealed record CentreToday(
    Guid CentreId, string Name, TimeZoneInfo Zone, DateTimeOffset AsOfUtc,
    IReadOnlyList<RoomToday> Rooms, IReadOnlyList<ChildToday> Children, IReadOnlyList<Finding> CentreFindings,
    IReadOnlyList<OnTheClock> NotInARoom, IReadOnlyList<AttendanceLine> Latest, int ReportEntries, IReadOnlyList<UnreadFrom> Unread)
{
    /// <summary>How many lines of what happened the page shows.</summary>
    public const int LatestLines = 10;

    public int Count(Whereabouts where) => Children.Count(c => c.Where == where);

    public IReadOnlyList<RoomToday> RoomsOver => Rooms.Where(r => r.Verdict.State == RoomState.Over).ToList();

    /// <summary>"66 of 68 children in", or that nobody was due and nobody came, as on a Saturday.</summary>
    public string InText => Children.Count == 0
        ? Words.Of("No children expected today")
        : Words.Of("{0} of {1} children in", Count(Whereabouts.Here), Children.Count);

    /// <summary>"1 absent, 2 due later", or null when every child is in.</summary>
    public string? OthersText
    {
        get
        {
            var parts = new List<string>();
            void Add(Whereabouts where, string words)
            {
                if (Count(where) is > 0 and var count)
                {
                    parts.Add(string.Format(System.Globalization.CultureInfo.CurrentCulture, words, count));
                }
            }
            Add(Whereabouts.NotHereYet, Words.Of("{0} not here yet"));
            Add(Whereabouts.DueLater, Words.Of("{0} due later"));
            Add(Whereabouts.Absent, Words.Of("{0} absent"));
            Add(Whereabouts.GoneHome, Words.Of("{0} gone home"));
            return parts.Count == 0 ? null : string.Join(", ", parts);
        }
    }

    /// <summary>"All 5 rooms within ratio" or "1 of 5 rooms over ratio".</summary>
    public string RoomsText => (Rooms.Count, RoomsOver.Count) switch
    {
        (0, _) => Words.Of("No rooms yet"),
        (var rooms, > 0 and var over) => Words.Of("{0} of {1} rooms over ratio", over, rooms),
        (1, _) => Words.Of("Its room is within ratio"),
        (var rooms, _) => Words.Of("All {0} rooms within ratio", rooms),
    };

    /// <summary>Works a centre's day out at a moment.</summary>
    /// <param name="due">The children expected today, each with the local time they usually arrive if it is known (<see cref="Expected"/>).</param>
    /// <param name="onTheClock">The staff clocked in or on a break.</param>
    public static CentreToday Of(ClassroomDay day, IReadOnlyDictionary<Guid, TimeOnly?> due, IReadOnlyList<OnTheClock> onTheClock, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(day);
        ArgumentNullException.ThrowIfNull(due);
        ArgumentNullException.ThrowIfNull(onTheClock);
        var state = new ClassroomState(day);
        var presence = state.Presence;
        var local = state.LocalTime(nowUtc);

        var children = new List<ChildToday>();
        foreach (var child in day.Children)
        {
            if (presence.Children.GetValueOrDefault(child.Id) is { } seen)
            {
                children.Add(new ChildToday(
                    child.Id, child.Name,
                    seen.Status switch
                    {
                        ChildStatus.Present => Whereabouts.Here,
                        ChildStatus.Absent => Whereabouts.Absent,
                        _ => Whereabouts.GoneHome,
                    },
                    seen.RoomId, seen.SinceUtc));
            }
            else if (child.RoomId is not null && due.TryGetValue(child.Id, out var arrives))
            {
                children.Add(new ChildToday(child.Id, child.Name, arrives > local ? Whereabouts.DueLater : Whereabouts.NotHereYet, DueAt: arrives));
            }
        }
        var ownRoom = day.Children.ToDictionary(c => c.Id, c => c.RoomId);

        var rooms = day.Rooms.Select(room =>
        {
            var verdict = state.Verdict(room, nowUtc);
            return new RoomToday(
                room.Id, room.Name, verdict, RatioWords.Rule(verdict, day.Rules), state.RoomFor(room, nowUtc),
                children.Where(c => c.RoomId == room.Id).ToList(),
                children.Where(c => c.RoomId != room.Id && ownRoom[c.Id] == room.Id).OrderBy(c => c.Where).ToList(),
                state.StaffIn(room.Id).Select(s => new StaffToday(s.Name, state.CountsIn(room, s, nowUtc))).ToList());
        }).ToList();

        var inRooms = presence.Staff.Keys.ToHashSet();
        var maySignIn = day.Staff.Select(s => s.Id).ToHashSet();
        return new CentreToday(
            day.CentreId, day.CentreName, state.TimeZone, nowUtc, rooms, children,
            [.. new[] { state.Premises().Finding }.OfType<Finding>(), .. state.Staffing(nowUtc)],
            onTheClock.Where(s => maySignIn.Contains(s.StaffId) && !inRooms.Contains(s.StaffId)).ToList(),
            LatestOf(state),
            DailyReport.Current(day.ReportEntries).Count,
            day.UnreadMessages
                .Select(u => (Child: state.Child(u.Key), u.Value))
                .Where(u => u.Child is not null)
                .Select(u => new UnreadFrom(u.Child!.Id, u.Child.Name, u.Value))
                .OrderBy(u => u.ChildName, StringComparer.CurrentCultureIgnoreCase)
                .ToList());
    }

    /// <summary>
    /// The children expected on a day, each with the local time they usually arrive, or null when it
    /// isn't known. A child with a usual week is expected on its days. One without is expected Monday
    /// to Friday: Alaga's choice, so that a centre that keeps no usual weeks isn't told on a Saturday
    /// that nobody has come. A child who hasn't started yet isn't expected.
    /// </summary>
    public static IReadOnlyDictionary<Guid, TimeOnly?> Expected(
        IEnumerable<(Guid Id, DateOnly? StartDate)> children, IReadOnlyDictionary<Guid, List<UsualWeekRow>> weeks, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(children);
        ArgumentNullException.ThrowIfNull(weeks);
        var expected = new Dictionary<Guid, TimeOnly?>();
        foreach (var (id, starts) in children)
        {
            if (starts > day)
            {
                continue;
            }
            if (UsualWeekRules.InForce(weeks.GetValueOrDefault(id) ?? [], day) is { } week)
            {
                if (week.On(day.DayOfWeek) is { } times)
                {
                    expected[id] = times.Arrives;
                }
            }
            else if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                expected[id] = null;
            }
        }
        return expected;
    }

    private static List<AttendanceLine> LatestOf(ClassroomState state)
    {
        var events = state.Day.Events;
        var undone = events.Where(e => e.Kind == AttendanceKind.Undone).Select(e => e.UndoesEventId).ToHashSet();
        return events
            .Where(e => e.Kind != AttendanceKind.Undone && !undone.Contains(e.Id))
            .OrderByDescending(e => e.OccurredAtUtc).ThenByDescending(e => e.ReceivedAtUtc).ThenByDescending(e => e.Id)
            .Select(e => (Event: e, Who: e.ChildId is { } child ? state.Child(child)?.Name : e.StaffMemberId is { } staff ? state.Staff(staff)?.Name : null))
            .Where(x => x.Who is not null)
            .Take(LatestLines)
            .Select(x => new AttendanceLine(x.Event.OccurredAtUtc, x.Event.Kind, x.Who!, x.Event.RoomId is { } room ? state.Room(room)?.Name : null))
            .ToList();
    }
}

/// <summary>A centre the person manages.</summary>
public sealed record ManagedCentre(Guid Id, string Name);

/// <summary>
/// Reads a centre's day for the office: owners, regional managers and directors, for the centres they
/// manage (<see cref="StaffAccess"/>). Nothing here is stored. <see cref="CentreWatch"/> keeps a page
/// that shows it up to date.
/// </summary>
public sealed class CentreTodayService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, AttendanceService attendance, ReportService reports)
{
    public const string Path = "/app/attendance";

    public static string PathFor(Guid centreId) => $"{Path}?centre={centreId}";

    /// <summary>The centres the person manages, by name.</summary>
    public async Task<IReadOnlyList<ManagedCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return (await db.Centres.AsNoTracking().Select(c => new ManagedCentre(c.Id, c.Name)).ToListAsync(cancellationToken))
            .Where(c => StaffAccess.CanManage(currentUser.User, c.Id))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>The centre's day up to now, or null for anyone who doesn't manage it.</summary>
    public async Task<CentreToday?> LoadAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        if (!StaffAccess.CanManage(currentUser.User, centreId))
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken) is not { } centre)
        {
            return null;
        }
        var today = attendance.TodayAt(centre);
        var children = await db.Children.AsNoTracking()
            .Where(c => c.CentreId == centreId)
            .Select(c => new { c.Id, c.FirstName, c.PreferredName, c.LastName, c.RoomId, c.DateOfBirth, c.StartDate })
            .ToListAsync(cancellationToken);
        var weeks = await ChildScheduleService.AllAsync(db, children.Select(c => c.Id).ToList(), cancellationToken);
        var day = new ClassroomDay(
            centre.Id, centre.Name, today, centre.TimeZoneId,
            new ProgramDay(centre.OpensAt, centre.ClosesAt, centre.IsOpen24Hours),
            await CentreDay.RoomsAsync(db, centreId, cancellationToken),
            children
                .Select(c => new ClassroomChild(c.Id, CentreDay.ChildName(c.FirstName, c.PreferredName, c.LastName), c.RoomId, c.DateOfBirth, []))
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            await CentreDay.StaffAsync(db, centre, today, cancellationToken),
            await CentreDay.RulesAsync(db, centre.Province, today, cancellationToken),
            UnlockedBy: null,
            (await attendance.DayAsync(centreId, today, cancellationToken)).Events,
            await reports.EntriesAsync(centreId, today, cancellationToken),
            Unread: await MessageService.UnreadAsync(db, centreId, cancellationToken));
        // Someone who forgot to clock out yesterday isn't here this morning.
        var (morning, _) = AttendanceService.DayInUtc(today, CentreTime.Zone(centre.TimeZoneId));
        var onTheClock = (await TimeClockService.OnTheClockAsync(db, centreId, cancellationToken))
            .Where(s => centre.IsOpen24Hours || s.SinceUtc >= morning)
            .ToList();
        return CentreToday.Of(day, CentreToday.Expected(children.Select(c => (c.Id, c.StartDate)), weeks, today), onTheClock, time.GetUtcNow());
    }
}
