using Alaga.Ratios;
using Alaga.Web.Incidents;
using Alaga.Web.Inspection;
using Alaga.Web.Schedule;

namespace Alaga.UnitTests;

/// <summary>Milestone 3.6, task 3: a room's records pack: its period, a day's comings and goings, and its layout.</summary>
public class RoomPackRulesTests
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
    private static readonly DateOnly Today = new(2026, 12, 6);
    private static readonly DateOnly Day = new(2026, 11, 18);

    [Fact]
    public void APack_IsAMonthOrLess_EndingNoLaterThanToday()
    {
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)), RoomPackRules.Month(new DateOnly(2026, 11, 17), Today));
        Assert.Equal((new DateOnly(2026, 12, 1), Today), RoomPackRules.Month(new DateOnly(2026, 12, 1), Today));
        Assert.Null(RoomPackRules.CheckPeriod(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), Today));
        Assert.Equal("A pack covers at most 31 days: choose a month or less.", RoomPackRules.CheckPeriod(new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1), Today));
        Assert.Equal("The last day can't be after today.", RoomPackRules.CheckPeriod(Today, Today.AddDays(1), Today));
        Assert.Equal("The first day must be on or before the last.", RoomPackRules.CheckPeriod(Today, Today.AddDays(-1), Today));
        Assert.Equal("Choose the first and last day.", RoomPackRules.CheckPeriod(null, Today, Today));
    }

    [Fact]
    public void ADaysAttendance_ListsWhoCameAndWent_InTheRoom_InTimeOrder()
    {
        var bees = Guid.NewGuid();
        var explorers = Guid.NewGuid();
        var maya = Guid.NewGuid();
        var leo = Guid.NewGuid();
        var kai = Guid.NewGuid();
        var zara = Guid.NewGuid();
        var grace = Guid.NewGuid();
        DateTimeOffset At(int hour, int minute = 0) => TimesheetRules.UtcOf(Day, new TimeOnly(hour, minute), Toronto);
        (AttendanceRecord, string?) Event(AttendanceKind kind, DateTimeOffset at, Guid? child = null, Guid? member = null, Guid? room = null, Guid? undoes = null, string? note = null) =>
            (new AttendanceRecord(Guid.NewGuid(), kind, at, at, child, member, room, undoes), note);
        (AttendanceRecord, string?) LeftFor(LeavingFor leavesFor, DateTimeOffset at) =>
            (new AttendanceRecord(Guid.NewGuid(), AttendanceKind.ChildCheckedOut, at, at, maya, LeftFor: leavesFor), null);
        var mistaken = Event(AttendanceKind.ChildCheckedIn, At(8, 5), zara, room: bees);
        var names = new Dictionary<Guid, string> { [maya] = "Maya Santos", [leo] = "Leo Okafor", [kai] = "Kai Nakamura", [zara] = "Zara Ahmed", [grace] = "Grace Lee", [bees] = "Busy Bees", [explorers] = "Little Explorers" };

        var (children, staff, inRoom) = RoomPackRules.Attendance(
            bees, child => child == kai ? bees : explorers,
            [
                Event(AttendanceKind.ChildCheckedOut, At(16, 30), maya),
                Event(AttendanceKind.ChildCheckedIn, At(8, 0), maya, room: bees),
                Event(AttendanceKind.ChildCheckedIn, At(8, 10), leo, room: explorers),
                Event(AttendanceKind.ChildMoved, At(10, 0), leo, room: bees),
                Event(AttendanceKind.ChildMoved, At(11, 0), leo, room: explorers),
                LeftFor(LeavingFor.School, At(8, 20)), Event(AttendanceKind.ChildCheckedIn, At(15, 20), maya, room: bees), LeftFor(LeavingFor.Home, At(15, 50)),
                Event(AttendanceKind.ChildCheckedIn, At(16, 0), maya, room: bees),
                Event(AttendanceKind.ChildAbsent, At(7, 0), kai, note: " Sick "),
                mistaken,
                Event(AttendanceKind.Undone, At(8, 6), undoes: mistaken.Item1.Id),
                Event(AttendanceKind.StaffSignedIn, At(7, 30), member: grace, room: bees),
                Event(AttendanceKind.StaffSignedIn, At(12, 0), member: grace, room: explorers),
                Event(AttendanceKind.StaffSignedOut, At(17, 0), member: grace),
            ],
            id => names[id], id => names[id], id => names[id], Toronto);

        Assert.Equal(
            [
                "Kai Nakamura absent: Sick.",
                "8:00 AM: Maya Santos checked in.",
                "8:20 AM: Maya Santos left for school.",
                "10:00 AM: Leo Okafor moved in from Little Explorers.",
                "11:00 AM: Leo Okafor moved to Little Explorers.",
                "3:20 PM: Maya Santos checked in.",
                "3:50 PM: Maya Santos left on their own, as a parent allowed.",
                "4:00 PM: Maya Santos checked in.",
                "4:30 PM: Maya Santos checked out.",
            ],
            children);
        Assert.Equal(["7:30 AM: Grace Lee signed in.", "12:00 PM: Grace Lee moved to Little Explorers."], staff);
        Assert.Equal(new HashSet<Guid> { maya, leo }, inRoom);
    }

    [Fact]
    public void WhatFamiliesSaidAboutADay_IsInThePack_WithWhoSaidItAndWhen()
    {
        // Gaps in the plan, task 2: Wednesday, November 18, 2026.
        static DateTimeOffset At(int hour, int minute) => TimesheetRules.UtcOf(Day, new TimeOnly(hour, minute), Toronto);
        var maya = Guid.NewGuid();
        AttendanceNoticeRecord away = new(Guid.NewGuid(), maya, AttendanceNoticeKind.Away, Day.AddDays(-1), Day.AddDays(1), Reason: AwayReason.Sick, Note: "Fever")
        {
            ToldBy = "Ana Santos", Heard = HeardBy.Phone, RecordedAtUtc = At(8, 0).AddDays(-1), RecordedBy = "Grace Lee",
        };
        AttendanceNoticeRecord called = new(Guid.NewGuid(), maya, AttendanceNoticeKind.NoAnswer, Day, Day, new(9, 20)) { RecordedAtUtc = At(9, 21), RecordedBy = "Grace Lee" };
        var said = RoomPackRules.Said("Maya Santos", [called, away], Day, Toronto).ToList();
        Assert.Equal(
            [
                "Maya Santos: Away from Tuesday, November 17 to Thursday, November 19. Sick. Fever. Ana Santos by phone, Nov 17, 8:00 AM, written down by Grace Lee.",
                "Maya Santos: Nobody answered at 9:20 AM on Wednesday, November 18. Written down by Grace Lee, 9:21 AM.",
            ],
            said);
        Assert.Empty(RoomPackRules.Said("Maya Santos", [called, away], Day.AddDays(2), Toronto));

        var day = new RoomPackDay(Day, [], [], [], [], [], [], said);
        Assert.False(day.IsEmpty);
        Assert.Equal(
            [(IncidentPdfMaker.Style.Label, "Word from families"), (IncidentPdfMaker.Style.Text, string.Join("\n", said))],
            RoomPackRules.Parts(new RoomPack(Guid.NewGuid(), "Busy Bees", "Maple Street", Day, Day, [day])).Skip(4));
    }

    [Fact]
    public void ThePack_HasAHeadingForEveryDay_AndSaysWhenNothingWasRecorded()
    {
        var empty = new RoomPackDay(Day, [], [], [], [], [], []);
        var full = new RoomPackDay(Day.AddDays(1), ["8:00 AM: Maya Santos checked in."], ["7:30 AM: Grace Lee signed in."],
            [new PackReport("Maya Santos", ["1:00 PM Napped 1:00 PM to 2:00 PM (1 h).", "1:15 PM Sleep check: on their back."])],
            ["10:30 AM: Maya Santos, Playground. Tripped."], ["11:00 AM: Maya Santos, Tylenol, 5 mL; given by Grace Lee."], ["Maya Santos: Built a tower (Engagement; by Grace Lee)"]);
        var pack = new RoomPack(Guid.NewGuid(), "Busy Bees", "Maple Street", Day, Day.AddDays(1), [empty, full]);

        Assert.Equal("Busy Bees: records, November 18, 2026 to November 19, 2026", RoomPackRules.Title(pack));
        Assert.Equal("busy-bees-records-2026-11-18-to-2026-11-19.pdf", RoomPackRules.FileName(pack));
        var parts = RoomPackRules.Parts(pack);
        Assert.Equal(
            [
                (IncidentPdfMaker.Style.Heading, "Wednesday, November 18, 2026"),
                (IncidentPdfMaker.Style.Small, "Nothing recorded."),
                (IncidentPdfMaker.Style.Heading, "Thursday, November 19, 2026"),
                (IncidentPdfMaker.Style.Label, "Attendance"),
                (IncidentPdfMaker.Style.Text, "8:00 AM: Maya Santos checked in."),
                (IncidentPdfMaker.Style.Label, "Staff in the room"),
                (IncidentPdfMaker.Style.Text, "7:30 AM: Grace Lee signed in."),
                (IncidentPdfMaker.Style.Label, "Daily reports"),
                (IncidentPdfMaker.Style.Text, "Maya Santos: 1:00 PM Napped 1:00 PM to 2:00 PM (1 h). 1:15 PM Sleep check: on their back."),
                (IncidentPdfMaker.Style.Label, "Incidents"),
                (IncidentPdfMaker.Style.Text, "10:30 AM: Maya Santos, Playground. Tripped."),
                (IncidentPdfMaker.Style.Label, "Medication given"),
                (IncidentPdfMaker.Style.Text, "11:00 AM: Maya Santos, Tylenol, 5 mL; given by Grace Lee."),
                (IncidentPdfMaker.Style.Label, "Observations"),
                (IncidentPdfMaker.Style.Text, "Maya Santos: Built a tower (Engagement; by Grace Lee)"),
            ],
            parts.Skip(3));
        Assert.Equal((IncidentPdfMaker.Style.Title, RoomPackRules.Title(pack)), parts[0]);
        // The PDF is made, and opens with the PDF header.
        var pdf = IncidentPdfMaker.Make(parts, RoomPackRules.Title(pack), pack.CentreName, DateTimeOffset.UtcNow, "footer");
        Assert.Equal("%PDF-"u8.ToArray(), pdf[..5]);
    }
}
