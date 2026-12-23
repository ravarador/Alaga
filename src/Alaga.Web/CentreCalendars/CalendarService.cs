using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Outings;
using Alaga.Web.Push;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.CentreCalendars;

/// <summary>A centre whose calendar the signed-in person keeps, with its rooms and the day there now.</summary>
/// <param name="OpensAt">Its opening hours, for a closing time to fall between; null for a centre that never closes.</param>
public sealed record CalendarCentre(
    Guid Id, string Name, string Province, DateOnly Today, TimeOnly? OpensAt, TimeOnly? ClosesAt, IReadOnlyList<CalendarRoom> Rooms);

public sealed record CalendarRoom(Guid Id, string Name);

/// <summary>A day in the calendar as the office sees it.</summary>
/// <param name="RoomNames">The rooms it is about; none for the whole centre.</param>
/// <param name="Version">When what it says was written, so that a change starts from what the person saw.</param>
/// <param name="By">Who wrote it, or changed or removed it last.</param>
/// <param name="ToldAt">When families were last told, in the centre's time.</param>
/// <param name="ToTell">What families don't know yet: that it is there, that it changed, or that it is off; null when they know.</param>
public sealed record CalendarRow(
    CalendarEntry Entry, IReadOnlyList<string> RoomNames, DateTimeOffset Version, string By, DateTimeOffset? ToldAt, CalendarNote? ToTell);

/// <summary>What a director typed in: the day, and the rooms it is about, or null for the whole centre.</summary>
public sealed record CalendarDayInput(CalendarInput Day, IReadOnlyCollection<Guid>? RoomIds);

/// <summary>An outing on one day, which has its own page.</summary>
/// <param name="What">"Calgary Zoo, 9:30 AM to 2:00 PM".</param>
public sealed record CalendarOuting(Guid Id, DateOnly Day, string What, IReadOnlyList<string> RoomNames);

/// <summary>A centre's calendar for the office.</summary>
/// <param name="Coming">What is still to come or under way, by day.</param>
/// <param name="Outings">The outings of one day still to come.</param>
/// <param name="ToTell">What families don't know yet, by day.</param>
/// <param name="Past">What is over, the last first.</param>
/// <param name="Holidays">The next year's holidays on which the centre isn't closed yet.</param>
public sealed record CentreCalendarView(
    CalendarCentre Centre, IReadOnlyList<CalendarRow> Coming, IReadOnlyList<CalendarOuting> Outings, IReadOnlyList<CalendarRow> ToTell,
    IReadOnlyList<CalendarRow> Past, IReadOnlyList<Holiday> Holidays);

/// <summary>A day in the calendar as a parent sees it.</summary>
/// <param name="When">The day or days in words, and <paramref name="What"/> happens then.</param>
/// <param name="For">Whom it is about: the rooms when it isn't the whole centre; for an outing, the child.</param>
/// <param name="Path">Its own page, for an outing.</param>
public sealed record FamilyCalendarLine(DateOnly FirstDay, DateOnly LastDay, string When, string What, string? Note = null, string? For = null, string? Path = null);

/// <summary>The calendar of a centre a parent's children go to: what is about them.</summary>
public sealed record FamilyCalendar(Guid CentreId, string CentreName, DateOnly Today, IReadOnlyList<FamilyCalendarLine> Lines);

/// <summary>
/// A centre's calendar: closed days, early closings, days without school and events (gaps in the plan,
/// task 7). The people who run a centre keep it, and tell the families of the rooms it is about when it is
/// ready. The tablets, Attendance, the staff schedule and Alberta's claim and fees go by it at once,
/// whether or not families were told.
/// </summary>
public sealed class CalendarService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, IEmailSender email,
    FamilyService? family = null, ClassroomChanges? changes = null, FamilyPushQueue? toFamilies = null)
{
    public const string Path = "/app/calendar";

    /// <summary>Where parents see it.</summary>
    public const string FamilyPath = $"{AppAreas.FamilyPath}/calendar";

    public const string NotAllowed = "You can't change this centre's calendar.";

    public const string NotFound = "That isn't in the calendar any more.";

    public const string ChangedMeanwhile = "Someone else changed the calendar a moment ago. Load the page again to see it.";

    /// <summary>How many of the days that are over the page shows.</summary>
    public const int PastShown = 50;

    /// <summary>How many days ahead a classroom tablet knows the calendar, also when it is offline.</summary>
    public const int TabletDaysAhead = 14;

    /// <summary>How far ahead a parent sees days beside their children, and how many at most. All of it is on its own page.</summary>
    public const int SoonDays = 31;

    public const int SoonShown = 4;

    public static string PathFor(Guid centreId) => $"{Path}?centre={centreId}";

    /// <summary>The centres whose calendar the signed-in person keeps, by name.</summary>
    public async Task<IReadOnlyList<ManagedCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return (await db.Centres.AsNoTracking().Select(c => new ManagedCentre(c.Id, c.Name)).ToListAsync(cancellationToken))
            .Where(c => ChildrenAccess.CanManage(currentUser.User, c.Id))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>A centre's calendar; null when it isn't the signed-in person's to keep.</summary>
    public async Task<CentreCalendarView?> LoadAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreAsync(db, centreId, cancellationToken) is not { } centre)
        {
            return null;
        }
        var today = TodayAt(centre);
        var rooms = await RoomsAsync(db, centreId, cancellationToken);
        var open = await MaybeToTell(db.CalendarDays.AsNoTracking(), centreId, today).ToListAsync(cancellationToken);
        var past = await db.CalendarDays.AsNoTracking().Include(d => d.Rooms)
            .Where(d => d.CentreId == centreId && d.LastDay < today && d.RemovedAtUtc == null)
            .OrderByDescending(d => d.FirstDay).ThenByDescending(d => d.LastDay)
            .Take(PastShown)
            .ToListAsync(cancellationToken);
        var outings = await db.Outings.AsNoTracking().Include(o => o.Rooms)
            .Where(o => o.CentreId == centreId && o.EndedAtUtc == null && o.Day >= today)
            .ToListAsync(cancellationToken);
        var coming = open.Where(d => d.RemovedAtUtc is null && d.LastDay >= today).ToList();
        var closed = new CentreCalendar(coming.Select(d => d.ToEntry()));
        return new CentreCalendarView(
            new CalendarCentre(
                centre.Id, centre.Name, centre.Province, today, centre.IsOpen24Hours ? null : centre.OpensAt, centre.IsOpen24Hours ? null : centre.ClosesAt, rooms),
            Ordered(coming).Select(d => RowOf(d, centre, rooms, today)).ToList(),
            outings.OrderBy(o => o.Day).ThenBy(o => o.LeavesAt)
                .Select(o => new CalendarOuting(o.Id, o.Day!.Value, OutingWords.PlaceAndTimes(o.ToPlan()), NamesOf(rooms, o.Rooms.Select(r => r.RoomId)))).ToList(),
            Ordered(open).Select(d => RowOf(d, centre, rooms, today)).Where(r => r.ToTell is not null).ToList(),
            past.Select(d => RowOf(d, centre, rooms, today)).ToList(),
            HolidayList.Ahead(centre.Province, today).Where(h => !closed.IsClosed(h.Day)).ToList());
    }

    /// <summary>Puts a day in the calendar. Null when it is there; otherwise why not.</summary>
    /// <param name="roomIds">The rooms it is about; null, or all of them, for the whole centre.</param>
    public async Task<string?> AddAsync(Guid centreId, CalendarInput input, IReadOnlyCollection<Guid>? roomIds, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreAsync(db, centreId, cancellationToken) is not { } centre)
        {
            return Words.Of(NotAllowed);
        }
        var tidy = CalendarRules.Tidy(input);
        var rooms = await RoomsAsync(db, centreId, cancellationToken);
        if (Check(tidy, centre, roomIds, rooms) is { } problem)
        {
            return problem;
        }
        var about = About(roomIds, rooms);
        // A day that is already there, because it was sent twice or a colleague just added it, is kept once.
        // Two saves in the very same instant could both go in; the page then shows both, and one can be removed.
        var there = await OpenOnAsync(db, centreId, tidy.FirstDay!.Value, cancellationToken);
        if (there.Any(d => Says(d, tidy, about)))
        {
            return null;
        }
        db.CalendarDays.Add(NewDay(centre, tidy, about));
        await db.SaveChangesAsync(cancellationToken);
        changes?.Publish(centreId);
        return null;
    }

    /// <summary>Changes a day. Null when it is changed; otherwise why not.</summary>
    /// <param name="version">When what the person changed was written (<see cref="CalendarRow.Version"/>).</param>
    /// <param name="roomIds">The rooms it is about; null, or all of them, for the whole centre.</param>
    public async Task<string?> ChangeAsync(
        Guid id, DateTimeOffset version, CalendarInput input, IReadOnlyCollection<Guid>? roomIds, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var (day, centre, refused) = await OpenAsync(db, id, version, cancellationToken);
        if (day is null || centre is null)
        {
            return refused;
        }
        var tidy = CalendarRules.Tidy(input);
        var rooms = await RoomsAsync(db, centre.Id, cancellationToken);
        if (Check(tidy, centre, roomIds, rooms) is { } problem)
        {
            return problem;
        }
        // A holiday is kept by its English name, whichever language the director reads it in.
        if (tidy.Title == CalendarWords.Title(day.ToEntry()))
        {
            tidy = tidy with { Title = day.Title };
        }
        var about = About(roomIds, rooms);
        if (Says(day, tidy, about))
        {
            return null;
        }
        (day.Kind, day.FirstDay, day.LastDay, day.StartsAt, day.EndsAt) = (tidy.Kind, tidy.FirstDay!.Value, tidy.LastDay!.Value, tidy.StartsAt, tidy.EndsAt);
        (day.Title, day.Note, day.IsUnplanned) = (tidy.Title!, tidy.Note, tidy.IsUnplanned);
        db.CalendarDayRooms.RemoveRange(day.Rooms.Where(r => !about.Contains(r.RoomId)));
        db.CalendarDayRooms.AddRange(about.Except(day.Rooms.Select(r => r.RoomId)).Select(room => RoomOf(day, room)));
        (day.ChangedAtUtc, day.ChangedByName) = (time.GetUtcNow(), MyName());
        return await SaveAsync(db, centre.Id, cancellationToken);
    }

    /// <summary>Takes a day out of the calendar. Null when it is out; otherwise why not.</summary>
    public async Task<string?> RemoveAsync(Guid id, DateTimeOffset version, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var (day, centre, refused) = await OpenAsync(db, id, version, cancellationToken);
        if (day is null || centre is null)
        {
            return refused;
        }
        (day.RemovedAtUtc, day.RemovedByName) = (time.GetUtcNow(), MyName());
        return await SaveAsync(db, centre.Id, cancellationToken);
    }

    /// <summary>Closes the centre on holidays of the province's list. Null when they are in the calendar; otherwise why not.</summary>
    public async Task<string?> AddHolidaysAsync(Guid centreId, IReadOnlyCollection<DateOnly> days, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(days);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreAsync(db, centreId, cancellationToken) is not { } centre)
        {
            return Words.Of(NotAllowed);
        }
        var today = TodayAt(centre);
        var closed = new CentreCalendar((await OpenOnAsync(db, centreId, today, cancellationToken)).Select(d => d.ToEntry()));
        var chosen = HolidayList.Ahead(centre.Province, today).Where(h => days.Contains(h.Day)).ToList();
        if (chosen.Count == 0)
        {
            return Words.Of("Tick at least one holiday.");
        }
        db.CalendarDays.AddRange(chosen.Where(h => !closed.IsClosed(h.Day))
            .Select(h => NewDay(centre, new CalendarInput(CalendarKind.Closed, h.Day, h.Day, h.Name), [])));
        await db.SaveChangesAsync(cancellationToken);
        changes?.Publish(centreId);
        return null;
    }

    /// <summary>
    /// Tells the families of the rooms concerned about days in the calendar: all of it in one email to each
    /// parent, and on their phones. What went out, or why nothing did.
    /// </summary>
    /// <param name="words">Something the director wants to add, or null.</param>
    /// <param name="linkBase">The app's address, for the link in the emails.</param>
    public async Task<(CalendarTold? Told, string? Problem)> TellAsync(
        Guid centreId, IReadOnlyCollection<Guid> ids, string? words, string? linkBase, CancellationToken cancellationToken = default)
    {
        if (words?.Trim().Length > CalendarRules.MaxNoteLength)
        {
            return (null, Words.Of("The note is longer than {0} characters.", CalendarRules.MaxNoteLength));
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var (centre, days, problem) = await ToTellAsync(db, centreId, ids, cancellationToken);
        if (centre is null)
        {
            return (null, problem);
        }
        var today = TodayAt(centre);
        var rooms = await RoomsAsync(db, centreId, cancellationToken);
        var news = Ordered(days).Select(d => NewsOf(d, today)).ToList();
        // Marked before the emails go out, so that two directors at once, or an email that fails, never tell families twice.
        if (await MarkToldAsync(db, days, cancellationToken) is { } meanwhile)
        {
            return (null, meanwhile);
        }
        return (await CalendarEmails.SendAsync(
            db, email, toFamilies, centre, rooms, news, today, string.IsNullOrWhiteSpace(words) ? null : words.Trim(), linkBase, cancellationToken), null);
    }

    /// <summary>For days families know about already, from a letter or a note on the door: nothing goes out. Null when it is noted; otherwise why not.</summary>
    public async Task<string?> KnownAlreadyAsync(Guid centreId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var (centre, days, problem) = await ToTellAsync(db, centreId, ids, cancellationToken);
        return centre is null ? problem : await MarkToldAsync(db, days, cancellationToken);
    }

    /// <summary>
    /// The calendars of the centres the signed-in parent's children go to: what is still to come and about
    /// their rooms, and the outings their children's rooms go on.
    /// </summary>
    public async Task<IReadOnlyList<FamilyCalendar>> ForFamilyAsync(CancellationToken cancellationToken = default)
    {
        if (family is null)
        {
            return [];
        }
        var links = await family.MyLinksAsync(childId: null, cancellationToken);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var calendars = new List<FamilyCalendar>();
        foreach (var mine in links.Select(l => l.Child).GroupBy(c => c.CentreId))
        {
            var children = mine.ToList();
            var centre = children[0].Centre;
            var today = TodayAt(centre);
            var rooms = await RoomsAsync(db, centre.Id, cancellationToken);
            var days = (await OpenOnAsync(db, centre.Id, today, cancellationToken))
                .Select(d => d.ToEntry())
                .Where(e => children.Any(c => IsFor(e, c)))
                .Select(e => new FamilyCalendarLine(
                    e.FirstDay, e.LastDay, CalendarWords.When(e, today), CalendarWords.What(e), e.Note,
                    e.IsForWholeCentre ? null : CalendarWords.OnlyFor(NamesOf(rooms, e.RoomIds!))));
            var roomIds = children.Select(c => c.RoomId).OfType<Guid>().ToList();
            var outings = (await db.Outings.AsNoTracking().Include(o => o.Rooms)
                    .Where(o => o.CentreId == centre.Id && o.EndedAtUtc == null && o.Day >= today && o.Rooms.Any(r => roomIds.Contains(r.RoomId)))
                    .ToListAsync(cancellationToken))
                .OrderBy(o => o.LeavesAt)
                .SelectMany(o => children
                    .Where(c => o.Rooms.Any(r => r.RoomId == c.RoomId) && OutingRules.IsThere(o.ToPlan(), c.StartDate))
                    .Select(c => new FamilyCalendarLine(
                        o.Day!.Value, o.Day.Value, CalendarWords.DayOf(o.Day.Value, today), Words.Of("Outing: {0}", OutingWords.PlaceAndTimes(o.ToPlan())), null,
                        AttendanceNoticeService.GoesBy(c), OutingService.FamilyPathOf(c.Id))));
            // A stable sort: on one day closings and events come before the outings.
            calendars.Add(new FamilyCalendar(centre.Id, centre.Name, today, [.. days.Concat(outings).OrderBy(l => l.FirstDay)]));
        }
        return [.. calendars.OrderBy(c => c.CentreName, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>What a parent sees of it beside their children: the next few within a month, from all their centres.</summary>
    public static IReadOnlyList<FamilyCalendarLine> Soon(IReadOnlyList<FamilyCalendar> calendars) =>
        [.. calendars.SelectMany(c => c.Lines.Where(l => l.FirstDay <= c.Today.AddDays(SoonDays))).OrderBy(l => l.FirstDay).Take(SoonShown)];

    /// <summary>What a centre's calendar has about any day of a stretch, for everything that goes by it.</summary>
    internal static async Task<CentreCalendar> OfAsync(AlagaDbContext db, Guid centreId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        new((await db.CalendarDays.AsNoTracking().Include(d => d.Rooms)
                .Where(d => d.CentreId == centreId && d.RemovedAtUtc == null && d.FirstDay <= to && d.LastDay >= from)
                .ToListAsync(cancellationToken))
            .Select(d => d.ToEntry()));

    /// <summary>Whether a day is about a child: their room, and by its last day they have started.</summary>
    internal static bool IsFor(CalendarEntry entry, Child child) => entry.IsAbout(child.RoomId) && !(child.StartDate > entry.LastDay);

    /// <summary>The days a person chose to tell families about, those already told or over left out, with their centre; or why there are none.</summary>
    private async Task<(Centre? Centre, List<CalendarDay> Days, string? Problem)> ToTellAsync(
        AlagaDbContext db, Guid centreId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        if (await CentreAsync(db, centreId, cancellationToken) is not { } centre)
        {
            return (null, [], Words.Of(NotAllowed));
        }
        var today = TodayAt(centre);
        var days = (await MaybeToTell(db.CalendarDays, centreId, today).Where(d => ids.Contains(d.Id)).ToListAsync(cancellationToken))
            .Where(d => NewsOf(d, today).Note is not null)
            .ToList();
        return days.Count > 0 ? (centre, days, null)
            : (null, days, ids.Count == 0 ? Words.Of("Tick at least one day.") : Words.Of(ChangedMeanwhile));
    }

    private async Task<string?> MarkToldAsync(AlagaDbContext db, List<CalendarDay> days, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        days.ForEach(d => d.Tell(now));
        return await SavedAsync(db, cancellationToken) ? null : Words.Of(ChangedMeanwhile);
    }

    /// <summary>A day the signed-in person may change, with its centre; or why they can't.</summary>
    private async Task<(CalendarDay? Day, Centre? Centre, string? Refused)> OpenAsync(
        AlagaDbContext db, Guid id, DateTimeOffset version, CancellationToken cancellationToken)
    {
        var day = await db.CalendarDays.Include(d => d.Rooms).SingleOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (day is null || day.RemovedAtUtc is not null || await CentreAsync(db, day.CentreId, cancellationToken) is not { } centre)
        {
            return (null, null, Words.Of(NotFound));
        }
        return VersionOf(day) == version ? (day, centre, null) : (null, null, Words.Of(ChangedMeanwhile));
    }

    private async Task<string?> SaveAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        if (!await SavedAsync(db, cancellationToken))
        {
            return Words.Of(ChangedMeanwhile);
        }
        changes?.Publish(centreId);
        return null;
    }

    /// <summary>Saves, or says that someone else changed the day, took it out or told the families since it was read.</summary>
    private static async Task<bool> SavedAsync(AlagaDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    private async Task<Centre?> CentreAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken) =>
        ChildrenAccess.CanManage(currentUser.User, centreId)
            ? await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            : null;

    private static async Task<IReadOnlyList<CalendarRoom>> RoomsAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken) =>
        (await db.Rooms.AsNoTracking().Where(r => r.CentreId == centreId).Select(r => new CalendarRoom(r.Id, r.Name)).ToListAsync(cancellationToken))
        .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    /// <summary>What stands in a centre's calendar that isn't over on a day, in order.</summary>
    private static async Task<List<CalendarDay>> OpenOnAsync(AlagaDbContext db, Guid centreId, DateOnly day, CancellationToken cancellationToken) =>
        Ordered(await db.CalendarDays.AsNoTracking().Include(d => d.Rooms)
            .Where(d => d.CentreId == centreId && d.RemovedAtUtc == null && d.LastDay >= day)
            .ToListAsync(cancellationToken)).ToList();

    private static IEnumerable<CalendarDay> Ordered(IEnumerable<CalendarDay> days) =>
        days.OrderBy(d => d.FirstDay).ThenBy(d => d.Kind).ThenBy(d => d.StartsAt).ThenBy(d => d.Title, StringComparer.CurrentCultureIgnoreCase);

    /// <summary>What a centre has that isn't over on a day, also what was taken out, and what was changed after families were told.</summary>
    private static IQueryable<CalendarDay> MaybeToTell(IQueryable<CalendarDay> days, Guid centreId, DateOnly today) =>
        days.Include(d => d.Rooms).Where(d => d.CentreId == centreId && (d.LastDay >= today || d.ToldAtUtc < d.ChangedAtUtc));

    /// <summary>What a day says now, unless it is off or over, and what families were last told it says.</summary>
    private static CalendarNews NewsOf(CalendarDay day, DateOnly today) => new(
        day.RemovedAtUtc is null && day.LastDay >= today ? day.ToEntry() : null, day.ToldEntry(), today);

    private static CalendarRow RowOf(CalendarDay day, Centre centre, IReadOnlyList<CalendarRoom> rooms, DateOnly today) => new(
        day.ToEntry(), NamesOf(rooms, day.Rooms.Select(r => r.RoomId)), VersionOf(day), day.RemovedByName ?? day.ChangedByName ?? day.CreatedByName,
        day.ToldAtUtc is { } told ? TimeZoneInfo.ConvertTime(told, CentreTime.Zone(centre.TimeZoneId)) : null, NewsOf(day, today).Note);

    private static DateTimeOffset VersionOf(CalendarDay day) => day.ChangedAtUtc ?? day.CreatedAtUtc;

    private static List<string> NamesOf(IReadOnlyList<CalendarRoom> rooms, IEnumerable<Guid> ids)
    {
        var chosen = ids.ToHashSet();
        return rooms.Where(r => chosen.Contains(r.Id)).Select(r => r.Name).ToList();
    }

    /// <summary>What is wrong with a day to put in the calendar, or null.</summary>
    private string? Check(CalendarInput tidy, Centre centre, IReadOnlyCollection<Guid>? roomIds, IReadOnlyList<CalendarRoom> rooms) =>
        CalendarRules.Check(tidy, TodayAt(centre), centre.IsOpen24Hours ? null : centre.OpensAt, centre.IsOpen24Hours ? null : centre.ClosesAt)
        ?? (roomIds is { Count: 0 } ? Words.Of("Tick the rooms it is about.")
            : roomIds is not null && roomIds.Any(id => rooms.All(r => r.Id != id)) ? Words.Of("That room isn't at this centre.")
            : null);

    /// <summary>The rooms a day is about, none for the whole centre, which all of its rooms are.</summary>
    private static List<Guid> About(IReadOnlyCollection<Guid>? roomIds, IReadOnlyList<CalendarRoom> rooms)
    {
        var chosen = (roomIds ?? []).Distinct().ToList();
        return chosen.Count == rooms.Count ? [] : chosen;
    }

    /// <summary>Whether a stored day says just this.</summary>
    private static bool Says(CalendarDay day, CalendarInput tidy, IReadOnlyCollection<Guid> about) =>
        (day.Kind, day.FirstDay, day.LastDay, day.StartsAt, day.EndsAt, day.Title, day.Note, day.IsUnplanned)
            == (tidy.Kind, tidy.FirstDay, tidy.LastDay, tidy.StartsAt, tidy.EndsAt, tidy.Title, tidy.Note, tidy.IsUnplanned)
        && day.Rooms.Select(r => r.RoomId).ToHashSet().SetEquals(about);

    private CalendarDay NewDay(Centre centre, CalendarInput tidy, IReadOnlyCollection<Guid> about)
    {
        var day = new CalendarDay
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centre.Id,
            Kind = tidy.Kind,
            FirstDay = tidy.FirstDay!.Value,
            LastDay = tidy.LastDay!.Value,
            StartsAt = tidy.StartsAt,
            EndsAt = tidy.EndsAt,
            Title = tidy.Title!,
            Note = tidy.Note,
            IsUnplanned = tidy.IsUnplanned,
            CreatedAtUtc = time.GetUtcNow(),
            CreatedByName = MyName(),
        };
        day.Rooms.AddRange(about.Select(room => RoomOf(day, room)));
        return day;
    }

    private static CalendarDayRoom RoomOf(CalendarDay day, Guid roomId) => new()
    {
        Id = Guid.NewGuid(), OrganisationId = day.OrganisationId, CentreId = day.CentreId, CalendarDayId = day.Id, RoomId = roomId,
    };

    private DateOnly TodayAt(Centre centre) => CentreTime.DayAt(time.GetUtcNow(), centre.TimeZoneId);

    private string MyName()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User)?.Trim();
        return string.IsNullOrEmpty(name) ? "A director" : name[..Math.Min(name.Length, CalendarRules.MaxNameLength)];
    }
}
