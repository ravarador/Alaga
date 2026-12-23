using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared.Classroom;
using Alaga.Shared.Observations;
using Alaga.Shared.Reports;
using Alaga.Web.Attendance;
using Alaga.Web.Identity;
using Alaga.Web.Incidents;
using Alaga.Web.Reports;
using Alaga.Web.Schedule;
using Alaga.Web.Staff;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Inspection;

/// <summary>A room the person may export the records of.</summary>
public sealed record PackRoom(Guid Id, string Name);

/// <summary>One child's daily report for a day, as it stands.</summary>
public sealed record PackReport(string ChildName, IReadOnlyList<string> Entries);

/// <summary>A day of a room's records.</summary>
/// <param name="Said">What families said about the day, and when staff called and nobody answered (gaps in the plan, task 2).</param>
public sealed record RoomPackDay(
    DateOnly Day, IReadOnlyList<string> Attendance, IReadOnlyList<string> Staff, IReadOnlyList<PackReport> Reports,
    IReadOnlyList<string> Incidents, IReadOnlyList<string> Medication, IReadOnlyList<string> Observations, IReadOnlyList<string>? Said = null)
{
    public bool IsEmpty =>
        Attendance.Count + Staff.Count + Reports.Count + Incidents.Count + Medication.Count + Observations.Count + (Said?.Count ?? 0) == 0;
}

/// <summary>A room's records for a period, day by day (Milestone 3.6, task 3).</summary>
public sealed record RoomPack(Guid RoomId, string RoomName, string CentreName, DateOnly From, DateOnly To, IReadOnlyList<RoomPackDay> Days);

/// <summary>
/// The room records pack (Milestone 3.6, task 3): the build plan's "records export for any room and
/// date range", checked by exporting one room's month as a single PDF. Each day holds who came and
/// went (children and staff), the daily report of each child who was in the room as it stands after
/// corrections (sleep checks included, as the centre's record), incidents, medication given and
/// observations. What goes in is Alaga's choice of the records it keeps for a room; it isn't a
/// list from the regulation.
/// </summary>
public static class RoomPackRules
{
    /// <summary>The longest period one pack covers: a month and a day, so any calendar month fits. Alaga's limit.</summary>
    public const int MaxDays = 31;

    public static string? CheckPeriod(DateOnly? from, DateOnly? to, DateOnly today)
    {
        if (from is not { } first || to is not { } last)
        {
            return Words.Of("Choose the first and last day.");
        }
        if (first > last)
        {
            return Words.Of("The first day must be on or before the last.");
        }
        if (last > today)
        {
            return Words.Of("The last day can't be after today.");
        }
        return last.DayNumber - first.DayNumber + 1 > MaxDays ? Words.Of("A pack covers at most {0} days: choose a month or less.", MaxDays) : null;
    }

    /// <summary>The first and last day of the month <paramref name="month"/> falls in, the last no later than <paramref name="today"/>.</summary>
    public static (DateOnly From, DateOnly To) Month(DateOnly month, DateOnly today)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        return (first, last > today ? today : last);
    }

    /// <summary>
    /// A day's comings and goings for one room, in time order, from the day's attendance events
    /// (undone ones left out); and the children who were in the room at any time.
    /// </summary>
    public static (IReadOnlyList<string> Children, IReadOnlyList<string> Staff, IReadOnlySet<Guid> InRoom) Attendance(
        Guid roomId, Func<Guid, Guid?> centreRoomOfChild, IEnumerable<(AttendanceRecord Event, string? Note)> day,
        Func<Guid, string> childName, Func<Guid, string> staffName, Func<Guid, string> roomName, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(day);
        var list = day.ToList();
        var undone = list.Where(e => e.Event.Kind == AttendanceKind.Undone && e.Event.UndoesEventId is not null)
            .Select(e => e.Event.UndoesEventId!.Value).ToHashSet();
        var ordered = list.Where(e => e.Event.Kind != AttendanceKind.Undone && !undone.Contains(e.Event.Id))
            .OrderBy(e => e.Event.OccurredAtUtc).ThenBy(e => e.Event.ReceivedAtUtc).ThenBy(e => e.Event.Id);
        var childRoom = new Dictionary<Guid, Guid?>();
        var staffRoom = new Dictionary<Guid, Guid?>();
        var children = new List<string>();
        var staff = new List<string>();
        var inRoom = new HashSet<Guid>();
        foreach (var (e, note) in ordered)
        {
            var at = ReportWords.Time(e.OccurredAtUtc, zone);
            switch (e.Kind)
            {
                case AttendanceKind.ChildCheckedIn or AttendanceKind.ChildMoved when e is { ChildId: { } child, RoomId: { } room }:
                    var was = childRoom.GetValueOrDefault(child);
                    if (room == roomId && was != roomId)
                    {
                        children.Add(e.Kind == AttendanceKind.ChildCheckedIn || was is null
                            ? Words.Of("{0}: {1} checked in.", at, childName(child))
                            : Words.Of("{0}: {1} moved in from {2}.", at, childName(child), roomName(was.Value)));
                        inRoom.Add(child);
                    }
                    else if (room != roomId && was == roomId)
                    {
                        children.Add(Words.Of("{0}: {1} moved to {2}.", at, childName(child), roomName(room)));
                    }
                    childRoom[child] = room;
                    break;
                case AttendanceKind.ChildCheckedOut when e.ChildId is { } child:
                    if (childRoom.GetValueOrDefault(child) == roomId)
                    {
                        children.Add(e.LeftFor switch
                        {
                            LeavingFor.School => Words.Of("{0}: {1} left for school.", at, childName(child)),
                            LeavingFor.Home => Words.Of("{0}: {1} left on their own, as a parent allowed.", at, childName(child)),
                            _ => Words.Of("{0}: {1} checked out.", at, childName(child)),
                        });
                    }
                    childRoom[child] = null;
                    break;
                case AttendanceKind.ChildAbsent when e.ChildId is { } child:
                    if (centreRoomOfChild(child) == roomId)
                    {
                        children.Add(string.IsNullOrWhiteSpace(note) ? Words.Of("{0} absent.", childName(child)) : Words.Of("{0} absent: {1}.", childName(child), note.Trim()));
                    }
                    break;
                case AttendanceKind.StaffSignedIn when e is { StaffMemberId: { } member, RoomId: { } room }:
                    var before = staffRoom.GetValueOrDefault(member);
                    if (room == roomId && before != roomId)
                    {
                        staff.Add(Words.Of("{0}: {1} signed in.", at, staffName(member)));
                    }
                    else if (room != roomId && before == roomId)
                    {
                        staff.Add(Words.Of("{0}: {1} moved to {2}.", at, staffName(member), roomName(room)));
                    }
                    staffRoom[member] = room;
                    break;
                case AttendanceKind.StaffSignedOut when e.StaffMemberId is { } member:
                    if (staffRoom.GetValueOrDefault(member) == roomId)
                    {
                        staff.Add(Words.Of("{0}: {1} signed out.", at, staffName(member)));
                    }
                    staffRoom[member] = null;
                    break;
            }
        }
        return (children, staff, inRoom);
    }

    /// <summary>
    /// What was said about a child on a day, a line each, as it stands: that they were away, came late or
    /// were picked up by someone new, who said so and when; and the calls nobody answered.
    /// </summary>
    public static IEnumerable<string> Said(string childName, IEnumerable<AttendanceNoticeRecord> notices, DateOnly day, TimeZoneInfo zone) =>
        DayNotices.On(notices, day).All.Select(n => string.Join(" ",
            new[] { Words.Of("{0}: {1}.", childName, NoticeWords.WithDay(n)), NoticeWords.More(n), NoticeWords.Source(n, day, zone) + "." }.OfType<string>()));

    public static string Title(RoomPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        return Words.Of("{0}: records, {1}", pack.RoomName, InspectionRules.Period(pack.From, pack.To));
    }

    public static string FileName(RoomPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var room = new string(pack.RoomName.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray()).Trim('-');
        while (room.Contains("--", StringComparison.Ordinal))
        {
            room = room.Replace("--", "-", StringComparison.Ordinal);
        }
        return $"{(room.Length == 0 ? "room" : room)}-records-{pack.From:yyyy-MM-dd}-to-{pack.To:yyyy-MM-dd}.pdf";
    }

    /// <summary>The pack as the PDF lays it out: a heading for every day, and what was recorded, or that nothing was.</summary>
    public static IReadOnlyList<(IncidentPdfMaker.Style Style, string Text)> Parts(RoomPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var parts = new List<(IncidentPdfMaker.Style, string)>
        {
            (IncidentPdfMaker.Style.Title, Title(pack)),
            (IncidentPdfMaker.Style.Subtitle, pack.CentreName),
            (IncidentPdfMaker.Style.Small, Words.Of(
                "Each day: children's attendance and what their families said about it, staff signed in to the room, each child's daily report as it stands (sleep checks included), incidents, medication given and observations. Times are the centre's local time.")),
        };
        foreach (var day in pack.Days)
        {
            parts.Add((IncidentPdfMaker.Style.Heading, Dates.Format(day.Day, "dddd, MMMM d, yyyy")));
            if (day.IsEmpty)
            {
                parts.Add((IncidentPdfMaker.Style.Small, Words.Of("Nothing recorded.")));
                continue;
            }
            Section(parts, Words.Of("Attendance"), day.Attendance);
            Section(parts, Words.Of("Word from families"), day.Said ?? []);
            Section(parts, Words.Of("Staff in the room"), day.Staff);
            if (day.Reports.Count > 0)
            {
                parts.Add((IncidentPdfMaker.Style.Label, Words.Of("Daily reports")));
                foreach (var report in day.Reports)
                {
                    parts.Add((IncidentPdfMaker.Style.Text, Words.Of("{0}: {1}", report.ChildName, string.Join(" ", report.Entries))));
                }
            }
            Section(parts, Words.Of("Incidents"), day.Incidents);
            Section(parts, Words.Of("Medication given"), day.Medication);
            Section(parts, Words.Of("Observations"), day.Observations);
        }
        return parts;
    }

    private static void Section(List<(IncidentPdfMaker.Style, string)> parts, string label, IReadOnlyList<string> lines)
    {
        if (lines.Count > 0)
        {
            parts.Add((IncidentPdfMaker.Style.Label, label));
            parts.Add((IncidentPdfMaker.Style.Text, string.Join("\n", lines)));
        }
    }
}

/// <summary>
/// Builds a room's records pack (Milestone 3.6, task 3) for the centre's managers: owners,
/// regional managers and directors.
/// </summary>
public sealed class RoomPackService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    /// <summary>The rooms of a centre the person manages, by name; empty otherwise.</summary>
    public async Task<IReadOnlyList<PackRoom>> RoomsAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        if (!StaffAccess.CanManage(currentUser.User, centreId))
        {
            return [];
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return (await db.Rooms.AsNoTracking().Where(r => r.CentreId == centreId).Select(r => new { r.Id, r.Name }).ToListAsync(cancellationToken))
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(r => new PackRoom(r.Id, r.Name))
            .ToList();
    }

    /// <summary>
    /// A room's records from <paramref name="from"/> to <paramref name="to"/> (local days, both
    /// included); null when the room isn't there or isn't the person's to manage, or the period
    /// fails <see cref="RoomPackRules.CheckPeriod"/>.
    /// </summary>
    public async Task<RoomPack?> PackAsync(Guid roomId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var room = await db.Rooms.AsNoTracking()
            .Where(r => r.Id == roomId)
            .Select(r => new { r.Id, r.Name, r.CentreId, CentreName = r.Centre.Name, r.Centre.TimeZoneId })
            .SingleOrDefaultAsync(cancellationToken);
        if (room is null || !StaffAccess.CanManage(currentUser.User, room.CentreId))
        {
            return null;
        }
        var zone = CentreTime.Zone(room.TimeZoneId);
        if (RoomPackRules.CheckPeriod(from, to, TimesheetRules.LocalDay(time.GetUtcNow(), zone)) is not null)
        {
            return null;
        }
        var centreId = room.CentreId;
        var fromUtc = TimesheetRules.UtcOf(from, TimeOnly.MinValue, zone);
        var untilUtc = TimesheetRules.UtcOf(to.AddDays(1), TimeOnly.MinValue, zone);
        DateOnly DayOf(DateTimeOffset utc) => TimesheetRules.LocalDay(utc, zone);

        var children = await db.Children.AsNoTracking().Where(c => c.CentreId == centreId)
            .Select(c => new { c.Id, c.FirstName, c.LastName, c.PreferredName, c.RoomId })
            .ToDictionaryAsync(c => c.Id, cancellationToken);
        var staff = await db.Staff.AsNoTracking().Where(s => s.CentreId == centreId)
            .Select(s => new { s.Id, s.FullName }).ToDictionaryAsync(s => s.Id, s => s.FullName, cancellationToken);
        var rooms = await db.Rooms.AsNoTracking().Where(r => r.CentreId == centreId)
            .Select(r => new { r.Id, r.Name }).ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);
        string ChildName(Guid id) => children.TryGetValue(id, out var c)
            ? $"{(string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName)} {c.LastName}"
            : Words.Of("A child no longer on file");
        string StaffName(Guid id) => staff.GetValueOrDefault(id) ?? Words.Of("A staff member no longer on file");
        string RoomName(Guid id) => rooms.GetValueOrDefault(id) ?? Words.Of("another room");

        var events = (await db.AttendanceEvents.AsNoTracking()
                .Where(e => e.CentreId == centreId && e.OccurredAtUtc >= fromUtc && e.OccurredAtUtc < untilUtc)
                .Select(e => new { Record = new AttendanceRecord(e.Id, e.Kind, e.OccurredAtUtc, e.ReceivedAtUtc, e.ChildId, e.StaffMemberId, e.RoomId, e.UndoesEventId, e.LeftFor), e.Note })
                .ToListAsync(cancellationToken))
            .ToLookup(e => DayOf(e.Record.OccurredAtUtc), e => (e.Record, e.Note));
        var entries = await ReportService.EntriesInAsync(db, centreId, fromUtc, untilUtc, cancellationToken);
        var reports = DailyReport.Current(entries).ToLookup(e => (e.ChildId, DayOf(e.ShownAtUtc)));
        var incidents = (await db.Incidents.AsNoTracking()
                .Where(i => i.CentreId == centreId && i.OccurredAtUtc >= fromUtc && i.OccurredAtUtc < untilUtc)
                .ToListAsync(cancellationToken))
            .OrderBy(i => i.OccurredAtUtc)
            .ToLookup(i => (i.ChildId, DayOf(i.OccurredAtUtc)));
        var doses = (await db.MedicationDoses.AsNoTracking()
                .Where(d => d.CentreId == centreId && d.GivenAtUtc >= fromUtc && d.GivenAtUtc < untilUtc)
                .Join(db.MedicationAuthorizations, d => d.AuthorizationId, a => a.Id,
                    (d, a) => new { d.ChildId, d.GivenAtUtc, d.Note, d.RecordedByName, a.Medication, a.Amount })
                .ToListAsync(cancellationToken))
            .OrderBy(d => d.GivenAtUtc)
            .ToLookup(d => (d.ChildId, DayOf(d.GivenAtUtc)));
        var observations = await db.Observations.AsNoTracking()
            .Where(o => o.CentreId == centreId && o.ObservedOn >= from && o.ObservedOn <= to)
            .Select(o => new { o.Id, o.ObservedOn, o.Text, o.Foundations, o.RecordedByName, o.RecordedAtUtc, Children = o.Children.Select(c => c.ChildId).ToList() })
            .ToListAsync(cancellationToken);

        var notices = await AttendanceNoticeService.StandingAsync(db, centreId, from, to, cancellationToken);

        var days = new List<RoomPackDay>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            var (attendance, staffLines, inRoom) = RoomPackRules.Attendance(
                roomId, id => children.GetValueOrDefault(id)?.RoomId, events[day], ChildName, StaffName, RoomName, zone);
            var ordered = inRoom.OrderBy(ChildName, StringComparer.CurrentCultureIgnoreCase).ToList();
            var said = notices.Select(n => n.Key).Where(id => inRoom.Contains(id) || children.GetValueOrDefault(id)?.RoomId == roomId)
                .OrderBy(ChildName, StringComparer.CurrentCultureIgnoreCase)
                .SelectMany(id => RoomPackRules.Said(ChildName(id), notices[id], day, zone))
                .ToList();
            var dayReports = ordered
                .Select(child => new PackReport(ChildName(child), reports[(child, day)].Select(e => $"{ReportWords.Time(e.ShownAtUtc, zone)} {ReportWords.Describe(e, zone)}").ToList()))
                .Where(r => r.Entries.Count > 0)
                .ToList();
            var dayIncidents = ordered.SelectMany(child => incidents[(child, day)]).OrderBy(i => i.OccurredAtUtc)
                .Select(i => IncidentLine(i, ChildName(i.ChildId), zone)).ToList();
            var dayDoses = ordered.SelectMany(child => doses[(child, day)]).OrderBy(d => d.GivenAtUtc)
                .Select(d => Words.Of("{0}: {1}, {2}, {3}; given by {4}.", ReportWords.Time(d.GivenAtUtc, zone), ChildName(d.ChildId), d.Medication, d.Amount, d.RecordedByName)
                    + (d.Note is { Length: > 0 } note ? $" {note}" : ""))
                .ToList();
            var dayObservations = observations
                .Where(o => o.ObservedOn == day && o.Children.Any(inRoom.Contains))
                .OrderBy(o => o.RecordedAtUtc)
                .Select(o => (o.Text, o.RecordedByName, Shows: ObservationRules.List(o.Foundations),
                    Of: string.Join(", ", o.Children.Where(inRoom.Contains).Select(ChildName).Order(StringComparer.CurrentCultureIgnoreCase))))
                .Select(o => o.Shows.Length == 0
                    ? Words.Of("{0}: {1} (by {2})", o.Of, o.Text, o.RecordedByName)
                    : Words.Of("{0}: {1} ({2}; by {3})", o.Of, o.Text, o.Shows, o.RecordedByName))
                .ToList();
            days.Add(new RoomPackDay(day, attendance, staffLines, dayReports, dayIncidents, dayDoses, dayObservations, said));
        }
        return new RoomPack(room.Id, room.Name, room.CentreName, from, to, days);
    }

    /// <summary>The pack as a PDF; null as for <see cref="PackAsync"/>.</summary>
    public async Task<IncidentPdfFile?> PdfAsync(Guid roomId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        var pack = await PackAsync(roomId, from, to, cancellationToken);
        if (pack is null)
        {
            return null;
        }
        var content = IncidentPdfMaker.Make(RoomPackRules.Parts(pack), RoomPackRules.Title(pack), pack.CentreName, time.GetUtcNow(),
            $"{pack.CentreName}, {RoomPackRules.Title(pack)}");
        return new IncidentPdfFile(content, RoomPackRules.FileName(pack));
    }

    private static string IncidentLine(Incident incident, string childName, TimeZoneInfo zone)
    {
        var text = Words.Of("{0}: {1}", ReportWords.Time(incident.OccurredAtUtc, zone), $"{childName}, {incident.Location}. {incident.WhatHappened}");
        if (incident.Injury is { } injury)
        {
            text += " " + Words.Of("Injury: {0}.", injury);
        }
        if (incident.FirstAid is { } firstAid)
        {
            text += " " + Words.Of("First aid: {0}.", firstAid);
        }
        text += incident.SignedAtUtc is { } signed
            ? " " + Words.Of("Signed by {0}, {1}.", incident.SignedByName, Alaga.Shared.DisplayTime.Format(signed, zone))
            : " " + Words.Of("Not signed by the family.");
        return $"{text} {Words.Of("Logged by {0}.", incident.RecordedByName)}";
    }
}
