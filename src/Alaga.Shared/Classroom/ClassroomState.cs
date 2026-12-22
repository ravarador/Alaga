using Alaga.Data.Entities;
using Alaga.Ratios;

namespace Alaga.Shared.Classroom;

/// <summary>Where an entry the tablet made stands with the store.</summary>
public enum EntryStatus
{
    /// <summary>Sent, or about to be; the store hasn't answered yet.</summary>
    Saving,

    /// <summary>Sending failed; it is sent again when the connection allows.</summary>
    Waiting,

    /// <summary>The store refused it. It no longer counts; the educator sees why.</summary>
    Refused,
}

/// <summary>
/// An entry the tablet made that the store hasn't confirmed: an attendance entry, or a daily
/// report entry (Milestone 1.3, task 2). Both wait in one queue, in the order they were made.
/// </summary>
public sealed class PendingEntry
{
    public PendingEntry(ClassroomEntry entry, DateTimeOffset addedAtUtc)
    {
        Entry = entry;
        AddedAtUtc = addedAtUtc;
    }

    public PendingEntry(ReportEntryRecord report, DateTimeOffset addedAtUtc)
    {
        Report = report;
        AddedAtUtc = addedAtUtc;
    }

    /// <summary>The attendance entry, or null for a report entry.</summary>
    public ClassroomEntry? Entry { get; }

    /// <summary>The daily report entry, or null for an attendance entry.</summary>
    public ReportEntryRecord? Report { get; }

    public Guid Id => Entry?.Id ?? Report!.Id;

    public DateTimeOffset AddedAtUtc { get; }

    public EntryStatus Status { get; internal set; } = EntryStatus.Saving;

    public string? Reason { get; internal set; }

    /// <summary>
    /// True once the entry has waited too long to call it "Saving…": the screen then says it isn't
    /// saved yet (phase-1 spike, section 2, rule 3).
    /// </summary>
    public bool IsLate(DateTimeOffset nowUtc) =>
        Status == EntryStatus.Waiting || (Status == EntryStatus.Saving && nowUtc - AddedAtUtc >= ClassroomState.NotSavedAfter);
}

/// <summary>One child as a room's list shows them.</summary>
/// <param name="Presence">Where they are now, or null when they haven't arrived.</param>
public sealed record ChildRow(ClassroomChild Child, ChildPresence? Presence, PendingEntry? Pending)
{
    public bool IsPresent => Presence?.Status == ChildStatus.Present;
}

/// <summary>
/// A centre's day on a classroom tablet: the stored events plus the tablet's own entries that
/// aren't confirmed yet, and the live state worked out from them with the ratio guard (Milestone
/// 1.2, task 5). Plain code with no server, so the app in 1.7 can use it offline (phase-1 spike,
/// sections 2 and 3). An entry counts as soon as it is made: the child is in the room whatever the
/// connection is doing.
/// </summary>
public sealed class ClassroomState
{
    /// <summary>How long "Saving…" shows before the screen says an entry isn't saved yet.</summary>
    public static readonly TimeSpan NotSavedAfter = TimeSpan.FromSeconds(3);

    private readonly List<PendingEntry> pending = [];

    /// <summary>
    /// Entries the store confirmed, each with its place in the order of saves, until a day loaded
    /// after it was saved replaces the day: a load that started earlier may not hold it.
    /// </summary>
    private readonly List<(long Save, AttendanceRecord? Event, ReportEntryRecord? Report)> confirmed = [];
    private long saves;
    private Dictionary<Guid, ClassroomChild> children = [];
    private Dictionary<Guid, ClassroomStaff> staff = [];

    public ClassroomState(ClassroomDay day)
    {
        Day = day;
        Index();
    }

    public ClassroomDay Day { get; private set; }

    public TimeZoneInfo TimeZone { get; private set; } = TimeZoneInfo.Utc;

    /// <summary>Entries not confirmed yet, in the order they were made, refused ones included.</summary>
    public IReadOnlyList<PendingEntry> Pending => pending;

    /// <summary>Entries still to send, in order.</summary>
    public IEnumerable<PendingEntry> ToSend => pending.Where(p => p.Status != EntryStatus.Refused);

    /// <summary>The entries still to send, as the device keeps them (Milestone 1.7, task 4).</summary>
    public IReadOnlyList<QueuedEntry> Queue => ToSend.Select(p => new QueuedEntry(p.AddedAtUtc, p.Entry, p.Report)).ToList();

    /// <summary>
    /// Takes back the entries the device kept from before the app last stopped (Milestone 1.7,
    /// task 4), behind any made since, in their order. They wait to be sent, so they show as not
    /// saved yet. Entries the day already holds were sent before the app stopped and are left out.
    /// </summary>
    /// <returns>How many were taken back.</returns>
    public int Restore(IEnumerable<QueuedEntry> queue)
    {
        ArgumentNullException.ThrowIfNull(queue);
        var known = Day.Events.Select(e => e.Id).Concat(Day.ReportEntries.Select(e => e.Id))
            .Concat(pending.Select(p => p.Id)).ToHashSet();
        var restored = 0;
        foreach (var item in queue)
        {
            PendingEntry? entry = item switch
            {
                { Entry: { } e } when known.Add(e.Id) => new PendingEntry(e, item.AddedAtUtc),
                { Entry: null, Report: { } r } when known.Add(r.Id) => new PendingEntry(r, item.AddedAtUtc),
                _ => null,
            };
            if (entry is not null)
            {
                entry.Status = EntryStatus.Waiting;
                pending.Add(entry);
                restored++;
            }
        }
        return restored;
    }

    /// <summary>Whether the day is today at the centre: a copy kept from an earlier day isn't shown as today's.</summary>
    public bool IsToday(DateTimeOffset nowUtc) => LocalDate(nowUtc) == Day.Date;

    /// <summary>
    /// An entry made before the day began at the centre: one kept on the device from an earlier
    /// day. It is still sent, with its own time, but doesn't count today.
    /// </summary>
    public bool IsBeforeTheDay(DateTimeOffset utc) => LocalDate(utc) < Day.Date;

    private DateOnly LocalDate(DateTimeOffset utc) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utc, TimeZone).DateTime);

    private bool CountsToday(PendingEntry item) =>
        !IsBeforeTheDay(item.Entry?.OccurredAtUtc ?? item.Report!.OccurredAtUtc);

    /// <summary>
    /// Call just before asking the store for the day; give the answer to <see cref="Replace"/>, so
    /// entries confirmed while the day was on its way aren't lost.
    /// </summary>
    public long LoadStarting() => saves;

    /// <summary>
    /// Takes a fresh copy of the day from the store. Entries the store now holds leave the pending
    /// list; the rest stay and still count. Entries the store confirmed after
    /// <paramref name="loadStarted"/> (from <see cref="LoadStarting"/>) stay too when the copy
    /// doesn't hold them: it may have been read before they were saved. Without it, the copy is
    /// taken to hold every entry confirmed so far.
    /// </summary>
    public void Replace(ClassroomDay day, long? loadStarted = null)
    {
        ArgumentNullException.ThrowIfNull(day);
        var stored = day.Events.Select(e => e.Id).Concat(day.ReportEntries.Select(e => e.Id)).ToHashSet();
        pending.RemoveAll(p => stored.Contains(p.Id));
        var after = loadStarted ?? saves;
        confirmed.RemoveAll(c => c.Save <= after || stored.Contains(c.Event?.Id ?? c.Report!.Id));
        Day = confirmed.Count == 0 ? day : day with
        {
            Events = [.. day.Events, .. confirmed.Where(c => c.Event is not null).Select(c => c.Event!)],
            Reports = [.. day.ReportEntries, .. confirmed.Where(c => c.Report is not null).Select(c => c.Report!)],
        };
        Index();
    }

    public PendingEntry Add(ClassroomEntry entry, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var item = new PendingEntry(entry, nowUtc);
        pending.Add(item);
        return item;
    }

    /// <summary>A daily report entry the tablet made (Milestone 1.3, task 2): it shows in the report at once.</summary>
    public PendingEntry AddReport(ReportEntryRecord entry, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var item = new PendingEntry(entry, nowUtc);
        pending.Add(item);
        return item;
    }

    /// <summary>The store confirmed the entry: it joins the day's events or report entries.</summary>
    public void MarkSaved(PendingEntry item, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!pending.Remove(item))
        {
            return;
        }
        saves++;
        if (!CountsToday(item))
        {
            return;
        }
        if (item.Entry is { } entry && Day.Events.All(e => e.Id != entry.Id))
        {
            var record = entry.ToRecord(nowUtc);
            Day = Day with { Events = [.. Day.Events, record] };
            confirmed.Add((saves, record, null));
        }
        if (item.Report is { } report && Day.ReportEntries.All(e => e.Id != report.Id))
        {
            var record = report with { ReceivedAtUtc = nowUtc };
            Day = Day with { Reports = [.. Day.ReportEntries, record] };
            confirmed.Add((saves, null, record));
        }
    }

    public static void MarkWaiting(PendingEntry item)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.Status = EntryStatus.Waiting;
    }

    public static void MarkSaving(PendingEntry item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Status == EntryStatus.Waiting)
        {
            item.Status = EntryStatus.Saving;
        }
    }

    public static void MarkRefused(PendingEntry item, string reason)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.Status = EntryStatus.Refused;
        item.Reason = reason;
    }

    /// <summary>The educator has read why an entry was refused.</summary>
    public void Dismiss(PendingEntry item) => pending.Remove(item);

    /// <summary>
    /// The stored events and the tablet's entries still counting, as the replay takes them. The
    /// store hasn't received the tablet's entries yet, so they sort after stored events made at
    /// the same moment, in the order they were made.
    /// </summary>
    public IEnumerable<AttendanceRecord> Events
    {
        get
        {
            var toSend = ToSend.Where(p => p.Entry is not null && CountsToday(p)).ToList();
            return Day.Events.Concat(toSend.Select((p, i) => p.Entry!.ToRecord(DateTimeOffset.MaxValue.AddTicks(i - toSend.Count))));
        }
    }

    /// <summary>Who is where, counting the tablet's own entries.</summary>
    public Presence Presence => AttendanceReplay.Replay(Events);

    public ClassroomChild? Child(Guid id) => children.GetValueOrDefault(id);

    public ClassroomStaff? Staff(Guid id) => staff.GetValueOrDefault(id);

    public ClassroomRoom? Room(Guid id) => Day.Rooms.FirstOrDefault(r => r.Id == id);

    /// <summary>
    /// A room's list: the children whose own room it is, and any other child who is in it now,
    /// by name.
    /// </summary>
    public IReadOnlyList<ChildRow> ChildrenFor(Guid roomId)
    {
        var presence = Presence;
        return Day.Children
            .Where(c => c.RoomId == roomId || presence.Children.GetValueOrDefault(c.Id) is { Status: ChildStatus.Present } p && p.RoomId == roomId)
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new ChildRow(c, presence.Children.GetValueOrDefault(c.Id), LatestPending(c.Id)))
            .ToList();
    }

    /// <summary>The staff signed in to a room now, by name.</summary>
    public IReadOnlyList<ClassroomStaff> StaffIn(Guid roomId) =>
        Presence.StaffIn(roomId).Select(Staff).OfType<ClassroomStaff>()
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>The room a staff member is signed in to, or null.</summary>
    public Guid? RoomOf(Guid staffMemberId) => Presence.Staff.GetValueOrDefault(staffMemberId)?.RoomId;

    /// <summary>The latest entry about a staff member that isn't confirmed yet.</summary>
    public PendingEntry? PendingForStaff(Guid staffMemberId) =>
        pending.LastOrDefault(p => p.Entry is { } e && e.StaffMemberId == staffMemberId);

    /// <summary>Children present in a room now.</summary>
    public int ChildrenPresentIn(Guid roomId) => Presence.ChildrenIn(roomId).Count(children.ContainsKey);

    /// <summary>The time now at the centre.</summary>
    public TimeOnly LocalTime(DateTimeOffset nowUtc) => TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, TimeZone).DateTime);

    /// <summary>
    /// The ratio guard's verdict for a room now (ratio-spec R1 to R5 and R8). Where only rest lowers
    /// the ratio (Alberta), the naps in the children's reports say who is resting.
    /// </summary>
    public RoomVerdict Verdict(ClassroomRoom room, DateTimeOffset nowUtc) => RatioGuard.Check(Now(room, nowUtc), Day.Rules);

    /// <summary>
    /// How many more children could come in to a room now, with the staff signed in to it: children of
    /// its own age group, awake, as long as the guard finds nothing wrong, and never more than the room
    /// is licensed for. None while it already breaks a rule. For the office, which decides where a
    /// child or a staff member goes.
    /// </summary>
    public int RoomFor(ClassroomRoom room, DateTimeOffset nowUtc)
    {
        var now = Now(room, nowUtc);
        if (RatioGuard.Check(now, Day.Rules).State == RoomState.Over)
        {
            return 0;
        }
        var newcomer = new ChildInRoom("", Day.Rules.For(room.AgeGroup).MinAgeMonths, IsResting: Day.Rules.ReducedRatios == ReducedRatios.RestOnly ? false : null);
        var children = now.Children.ToList();
        while (children.Count < room.LicensedCapacity)
        {
            children.Add(newcomer);
            if (RatioGuard.Check(now with { Children = children }, Day.Rules).State == RoomState.Over)
            {
                return children.Count - 1 - now.Children.Count;
            }
        }
        return children.Count - now.Children.Count;
    }

    /// <summary>A room as the ratio guard takes it: who is in it now, the time, and the centre's day.</summary>
    private RoomNow Now(ClassroomRoom room, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(room);
        var presence = Presence;
        var restOnly = Day.Rules.ReducedRatios == ReducedRatios.RestOnly;
        DateTimeOffset? restSince = room.RestPeriod is { } rest ? ToUtc(rest.StartsAt) : null;
        var inRoom = presence.ChildrenIn(room.Id).Select(Child).OfType<ClassroomChild>()
            .Select(c => new ChildInRoom(
                c.Name, AgeInMonths(c.DateOfBirth, Day.Date),
                restOnly ? RestRatio.IsResting(ReportFor(c.Id), nowUtc, restSince) : null))
            .ToList();
        var adults = presence.StaffIn(room.Id).Select(Staff).OfType<ClassroomStaff>().ToList();
        var supervisorCounts = adults
            .Where(a => a.Kind == AdultKind.Supervisor)
            .All(a => SupervisorCounts(a.Id, room, nowUtc));
        return new RoomNow(
            room.Name, room.AgeGroup, room.LicensedCapacity, inRoom,
            adults.Select(a => new AdultInRoom(a.Name, a.Kind, a.IsQualified, a.MayBeAlone)).ToList(),
            LocalTime(nowUtc), Day.Program, room.RestPeriod, SupervisorCounts: supervisorCounts,
            InfantsAtCentre: RatioGuard.InfantsAtCentre(
                RoomSizes, Day.Children.Select(c => AgeInMonths(c.DateOfBirth, Day.Date)), Day.Rules));
    }

    /// <summary>
    /// Whether a staff member counts toward the ratio of the room they are signed in to, for the list
    /// of its staff (ratio-spec R3 and R4).
    /// </summary>
    public bool CountsIn(ClassroomRoom room, ClassroomStaff member, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(member);
        var rule = Day.Rules.For(room.AgeGroup);
        return RatioGuard.Counts(
            member.Kind,
            member.Kind != AdultKind.Supervisor || rule.SupervisorAlwaysCounts || SupervisorCounts(member.Id, room, nowUtc),
            rule.ParentVolunteersCount);
    }

    private IEnumerable<(AgeGroup AgeGroup, int LicensedCapacity)> RoomSizes => Day.Rooms.Select(r => (r.AgeGroup, r.LicensedCapacity));

    /// <summary>
    /// R6, the minimum adults on the whole premises: everyone signed in to a room counts as an
    /// adult here, or in Alberta every staff member who is one (<see cref="RatioGuard.AdultsOnPremises"/>).
    /// Staff who aren't in a room, such as a cook, aren't counted (a known gap).
    /// </summary>
    public PremisesVerdict Premises()
    {
        var presence = Presence;
        var infantRooms = Day.Rooms.Where(r => AgeGroups.IsInfant(r.AgeGroup)).Select(r => r.Id).ToHashSet();
        var present = presence.Children
            .Where(c => c.Value.Status == ChildStatus.Present && children.ContainsKey(c.Key))
            .ToList();
        var infants = present.Count(c => c.Value.RoomId is { } room && infantRooms.Contains(room));
        var parentRooms = Day.Rooms.Where(r => Day.Rules.For(r.AgeGroup).ParentVolunteersCount).Select(r => r.Id).ToHashSet();
        var parentsCount = present.All(c => c.Value.RoomId is { } room && parentRooms.Contains(room));
        var adults = RatioGuard.AdultsOnPremises(presence.Staff.Keys.Select(id => (Staff(id)?.Kind, Staff(id)?.IsAdult ?? true)), parentsCount, Day.Rules);
        return RatioGuard.CheckPremises(infants, present.Count - infants, adults, Day.Rules);
    }

    /// <summary>
    /// What is missing from the share of qualified staff on duty, for each program with children here
    /// now (Alberta, <see cref="StaffingGuard.QualifiedShare"/>), or nothing. The other people who have
    /// to be on duty, the supervisor and someone with first aid, aren't checked here: a tablet knows who
    /// is signed in to a room, not who is in the office. The schedule checks them.
    /// </summary>
    public IReadOnlyList<Finding> Staffing(DateTimeOffset nowUtc)
    {
        if (!Day.Rules.OnDutyRules)
        {
            return [];
        }
        var presence = Presence;
        var local = LocalTime(nowUtc);
        return Day.Rooms
            .GroupBy(r => AgeGroups.ProgramOf(r.AgeGroup))
            .Where(p => p.Key is not null && p.Any(room => presence.ChildrenIn(room.Id).Any(children.ContainsKey)))
            .Select(p => StaffingGuard.QualifiedShare(
                p.Key!.Value,
                p.SelectMany(room => presence.StaffIn(room.Id).Select(Staff).OfType<ClassroomStaff>().Where(s => CountsIn(room, s, nowUtc)))
                    .Select(s => new PersonOnDuty(s.Kind, s.IsQualified, s.IsAdult)),
                local, Day.Rules)?.Finding)
            .OfType<Finding>()
            .ToList();
    }

    /// <summary>
    /// R4 for one supervisor in a room now: from the full-time staff the centre's rooms need (in
    /// Alberta, the rooms of the same program), the minutes the supervisor has been signed in to a
    /// room today, and the day's opening minutes. With no opening hours set, the day counts as 0
    /// minutes, so an Ontario supervisor counts only where the centre needs fewer than 5 full-time
    /// staff: the stricter reading.
    /// </summary>
    public bool SupervisorCounts(Guid staffMemberId, ClassroomRoom room, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(room);
        var needed = RatioGuard.FullTimeStaffNeeded(room.AgeGroup, RoomSizes, Day.Rules);
        var openMinutes = Day.Program switch
        {
            { IsOpen24Hours: true } => 24 * 60,
            { OpensAt: { } opens, ClosesAt: { } closes } when closes > opens => (int)(closes - opens).TotalMinutes,
            _ => 0,
        };
        return RatioGuard.SupervisorCounts(needed, MinutesSignedIn(staffMemberId, nowUtc), openMinutes, Day.Rules);
    }

    /// <summary>How many minutes a staff member has been signed in to a room today, up to now.</summary>
    public int MinutesSignedIn(Guid staffMemberId, DateTimeOffset nowUtc)
    {
        var events = Events.ToList();
        var undone = events.Where(e => e.Kind == AttendanceKind.Undone && e.UndoesEventId is not null)
            .Select(e => e.UndoesEventId!.Value).ToHashSet();
        var total = TimeSpan.Zero;
        DateTimeOffset? since = null;
        foreach (var e in events
            .Where(e => e.StaffMemberId == staffMemberId && e.Kind != AttendanceKind.Undone && !undone.Contains(e.Id))
            .OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.ReceivedAtUtc).ThenBy(e => e.Id))
        {
            if (e.Kind == AttendanceKind.StaffSignedIn)
            {
                since ??= e.OccurredAtUtc;
            }
            else if (e.Kind == AttendanceKind.StaffSignedOut && since is { } start)
            {
                total += e.OccurredAtUtc - start;
                since = null;
            }
        }
        if (since is { } open && nowUtc > open)
        {
            total += nowUtc - open;
        }
        return (int)total.TotalMinutes;
    }

    /// <summary>
    /// Whether a child's daily report is open: it opens when they are checked in, and stays open
    /// after they go home that day (Milestone 1.3, task 1).
    /// </summary>
    public bool ReportIsOpen(Guid childId) =>
        Events.Any(e => e.Kind == AttendanceKind.ChildCheckedIn && e.ChildId == childId && !IsUndone(e.Id));

    /// <summary>
    /// A child's report as it stands, counting the tablet's own entries not confirmed yet: those sort
    /// after stored entries made at the same moment, in the order they were made.
    /// </summary>
    public IReadOnlyList<ReportEntryRecord> ReportFor(Guid childId)
    {
        var toSend = ToSend.Where(p => p.Report is { } r && r.ChildId == childId && CountsToday(p)).ToList();
        return DailyReport.Current(Day.ReportEntries.Where(e => e.ChildId == childId)
            .Concat(toSend.Select((p, i) => p.Report! with { ReceivedAtUtc = DateTimeOffset.MaxValue.AddTicks(i - toSend.Count) })));
    }

    /// <summary>The tablet's own report entry not confirmed yet with this id, if any.</summary>
    public PendingEntry? PendingReport(Guid entryId) => pending.FirstOrDefault(p => p.Report?.Id == entryId);

    /// <summary>What the day's menu serves for a meal, or null when the menu doesn't say (Milestone 1.3, task 3).</summary>
    public string? MenuFood(MealKind meal) => Day.TodaysMenu.FirstOrDefault(m => m.Meal == meal)?.Food;

    /// <summary>
    /// The meal a new meal entry starts on, so the educator rarely has to choose it: of the meals
    /// on today's menu, the last one whose usual time has begun, or the first on the menu before
    /// then; with no menu, the meal whose usual time it is. The usual times are only for this
    /// starting choice, not a rule: breakfast until 9:30, morning snack until 11:00, lunch until
    /// 1:30 pm, afternoon snack until 4:30 pm, then dinner.
    /// </summary>
    public MealKind MealAt(DateTimeOffset nowUtc)
    {
        var local = LocalTime(nowUtc);
        var started = MealStarts.Where(m => m.Starts <= local).Select(m => m.Meal).ToList();
        var onMenu = Day.TodaysMenu.Select(m => m.Meal).ToHashSet();
        if (onMenu.Count == 0)
        {
            return started[^1];
        }
        var begun = started.Where(onMenu.Contains).ToList();
        return begun.Count > 0 ? begun[^1] : MealStarts.Select(m => m.Meal).First(onMenu.Contains);
    }

    private static readonly (MealKind Meal, TimeOnly Starts)[] MealStarts =
    [
        (MealKind.Breakfast, TimeOnly.MinValue),
        (MealKind.MorningSnack, new TimeOnly(9, 30)),
        (MealKind.Lunch, new TimeOnly(11, 0)),
        (MealKind.AfternoonSnack, new TimeOnly(13, 30)),
        (MealKind.Dinner, new TimeOnly(16, 30)),
    ];

    /// <summary>The UTC instant of a local time on the day at the centre; a time skipped by the clocks going forward moves on an hour.</summary>
    public DateTimeOffset ToUtc(TimeOnly local)
    {
        var at = Day.Date.ToDateTime(local, DateTimeKind.Unspecified);
        if (TimeZone.IsInvalidTime(at))
        {
            at = at.AddHours(1);
        }
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(at, TimeZone), TimeSpan.Zero);
    }

    private bool IsUndone(Guid eventId) => Events.Any(e => e.Kind == AttendanceKind.Undone && e.UndoesEventId == eventId);

    /// <summary>A child's age in whole months on a day: 14 months the day before their 15-month birthday, 15 on it.</summary>
    public static int AgeInMonths(DateOnly dateOfBirth, DateOnly on)
    {
        var months = (on.Year - dateOfBirth.Year) * 12 + on.Month - dateOfBirth.Month;
        // Born on the 31st: the month's birthday falls on its last day when the month is shorter.
        var birthdayThisMonth = Math.Min(dateOfBirth.Day, DateTime.DaysInMonth(on.Year, on.Month));
        if (on.Day < birthdayThisMonth)
        {
            months--;
        }
        return Math.Max(0, months);
    }

    private PendingEntry? LatestPending(Guid childId) => pending.LastOrDefault(p => p.Entry is { } e && e.ChildId == childId);

    private void Index()
    {
        children = Day.Children.ToDictionary(c => c.Id);
        staff = Day.Staff.ToDictionary(s => s.Id);
        TimeZone = CentreTime.ZoneOrNull(Day.TimeZoneId) ?? DisplayTime.DefaultTimeZone;
    }
}
