using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Auditing;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.2, task 3: replaying attendance events into who is where.</summary>
public class AttendanceTests
{
    private static readonly Guid Maya = Guid.NewGuid();
    private static readonly Guid Leo = Guid.NewGuid();
    private static readonly Guid Grace = Guid.NewGuid();
    private static readonly Guid BusyBees = Guid.NewGuid();
    private static readonly Guid TinySteps = Guid.NewGuid();

    private static readonly DateTimeOffset Morning = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    private static AttendanceRecord Event(
        AttendanceKind kind, int minutes, Guid? child = null, Guid? staff = null, Guid? room = null, Guid? undoes = null, Guid? id = null, int receivedMinutes = 0) =>
        new(id ?? Guid.NewGuid(), kind, Morning.AddMinutes(minutes), Morning.AddMinutes(Math.Max(minutes, receivedMinutes)), child, staff, room, undoes);

    [Fact]
    public void NoEvents_NobodyIsHere()
    {
        var presence = AttendanceReplay.Replay([]);

        Assert.Empty(presence.Children);
        Assert.Empty(presence.Staff);
    }

    [Fact]
    public void CheckInMoveAndCheckOut()
    {
        var events = new[]
        {
            Event(AttendanceKind.ChildCheckedIn, 0, Maya, room: TinySteps),
            Event(AttendanceKind.ChildMoved, 60, Maya, room: BusyBees),
            Event(AttendanceKind.ChildCheckedIn, 5, Leo, room: BusyBees),
            Event(AttendanceKind.ChildCheckedOut, 300, Leo),
        };

        var presence = AttendanceReplay.Replay(events);

        Assert.Equal(new ChildPresence(ChildStatus.Present, BusyBees, Morning.AddMinutes(60)), presence.Children[Maya]);
        Assert.Equal(new ChildPresence(ChildStatus.CheckedOut, null, Morning.AddMinutes(300)), presence.Children[Leo]);
        Assert.Equal([Maya], presence.ChildrenIn(BusyBees));
        Assert.Empty(presence.ChildrenIn(TinySteps));
    }

    [Fact]
    public void ACheckOut_KeepsWhereTheChildWent_UntilTheyComeBack()
    {
        // Alberta plan, task 18: to school in the morning, and back after it.
        var toSchool = Event(AttendanceKind.ChildCheckedOut, 80, Maya) with { LeftFor = LeavingFor.School };
        AttendanceRecord[] morning = [Event(AttendanceKind.ChildCheckedIn, 0, Maya, room: BusyBees), toSchool];

        Assert.Equal(new ChildPresence(ChildStatus.CheckedOut, null, Morning.AddMinutes(80), LeavingFor.School), AttendanceReplay.Replay(morning).Children[Maya]);
        Assert.Equal(
            new ChildPresence(ChildStatus.Present, BusyBees, Morning.AddMinutes(500)),
            AttendanceReplay.Replay([.. morning, Event(AttendanceKind.ChildCheckedIn, 500, Maya, room: BusyBees)]).Children[Maya]);
    }

    [Fact]
    public void ACheckIn_KeepsWhichParentDidIt_UntilStaffRecordSomethingElse()
    {
        // Gaps in the plan, task 3: a mother at the door in the morning, and the father in the afternoon.
        var came = Event(AttendanceKind.ChildCheckedIn, 0, Maya, room: BusyBees) with { ByParent = "Ana Santos" };
        var moved = Event(AttendanceKind.ChildMoved, 60, Maya, room: TinySteps);
        var left = Event(AttendanceKind.ChildCheckedOut, 300, Maya) with { ByParent = "Daniel Santos" };

        Assert.Equal("Ana Santos", AttendanceReplay.Replay([came]).Children[Maya].ByParent);
        Assert.Null(AttendanceReplay.Replay([came, moved]).Children[Maya].ByParent);
        Assert.Equal("Daniel Santos", AttendanceReplay.Replay([came, moved, left]).Children[Maya].ByParent);
        Assert.Null(AttendanceReplay.Replay([came, moved, left, Event(AttendanceKind.ChildCheckedIn, 310, Maya, room: BusyBees)]).Children[Maya].ByParent);
    }

    [Fact]
    public void ALateEvent_FromAnOfflineTablet_LandsWhereItHappened()
    {
        // The check-out reached the server first; the check-in, made earlier offline, arrives later.
        var events = new[]
        {
            Event(AttendanceKind.ChildCheckedOut, 300, Maya),
            Event(AttendanceKind.ChildCheckedIn, 0, Maya, room: BusyBees, receivedMinutes: 400),
        };

        Assert.Equal(ChildStatus.CheckedOut, AttendanceReplay.Replay(events).Children[Maya].Status);
    }

    [Fact]
    public void SameTime_TheOneStoredFirstComesFirst()
    {
        var events = new[]
        {
            Event(AttendanceKind.ChildMoved, 10, Maya, room: TinySteps, receivedMinutes: 12),
            Event(AttendanceKind.ChildMoved, 10, Maya, room: BusyBees, receivedMinutes: 11),
        };

        Assert.Equal(TinySteps, AttendanceReplay.Replay(events).Children[Maya].RoomId);
    }

    [Fact]
    public void Absence_AndALaterCheckIn()
    {
        var absent = AttendanceReplay.Replay([Event(AttendanceKind.ChildAbsent, 0, Maya)]);
        var cameAfterAll = AttendanceReplay.Replay([Event(AttendanceKind.ChildAbsent, 0, Maya), Event(AttendanceKind.ChildCheckedIn, 90, Maya, room: BusyBees)]);

        Assert.Equal(ChildStatus.Absent, absent.Children[Maya].Status);
        Assert.Equal(ChildStatus.Present, cameAfterAll.Children[Maya].Status);
    }

    [Fact]
    public void Undo_TakesBackTheEvent_WhereverItFalls()
    {
        var mistake = Guid.NewGuid();
        var events = new[]
        {
            Event(AttendanceKind.ChildCheckedIn, 0, Maya, room: BusyBees),
            Event(AttendanceKind.ChildCheckedIn, 2, Leo, room: BusyBees, id: mistake),
            // The undo arrives before the event it undoes is replayed: order doesn't matter.
            Event(AttendanceKind.Undone, 1, undoes: mistake),
        };

        var presence = AttendanceReplay.Replay(events);

        Assert.Equal([Maya], presence.ChildrenIn(BusyBees));
        Assert.False(presence.Children.ContainsKey(Leo));
    }

    [Fact]
    public void UndoingAMove_PutsTheChildBack()
    {
        var move = Guid.NewGuid();
        var events = new[]
        {
            Event(AttendanceKind.ChildCheckedIn, 0, Maya, room: TinySteps),
            Event(AttendanceKind.ChildMoved, 30, Maya, room: BusyBees, id: move),
            Event(AttendanceKind.Undone, 31, undoes: move),
        };

        Assert.Equal(TinySteps, AttendanceReplay.Replay(events).Children[Maya].RoomId);
    }

    [Fact]
    public void Staff_SignInMovesAndSignOut()
    {
        var staffMember2 = Guid.NewGuid();
        var events = new[]
        {
            Event(AttendanceKind.StaffSignedIn, 0, staff: Grace, room: TinySteps),
            Event(AttendanceKind.StaffSignedIn, 45, staff: Grace, room: BusyBees),
            Event(AttendanceKind.StaffSignedIn, 0, staff: staffMember2, room: TinySteps),
            Event(AttendanceKind.StaffSignedOut, 480, staff: staffMember2),
        };

        var presence = AttendanceReplay.Replay(events);

        Assert.Equal([Grace], presence.StaffIn(BusyBees));
        Assert.Empty(presence.StaffIn(TinySteps));
        Assert.False(presence.Staff.ContainsKey(staffMember2));
    }

    [Fact]
    public void ACheckOutWithNoCheckIn_StillApplies()
    {
        Assert.Equal(ChildStatus.CheckedOut, AttendanceReplay.Replay([Event(AttendanceKind.ChildCheckedOut, 0, Maya)]).Children[Maya].Status);
    }

    [Fact]
    public void AStoredEvent_BecomesARecord()
    {
        var stored = new AttendanceEvent
        {
            Id = Guid.NewGuid(), Kind = AttendanceKind.ChildCheckedIn, ChildId = Maya, RoomId = BusyBees,
            OccurredAtUtc = Morning, ReceivedAtUtc = Morning.AddSeconds(2),
        };

        Assert.Equal(new AttendanceRecord(stored.Id, AttendanceKind.ChildCheckedIn, Morning, Morning.AddSeconds(2), Maya, null, BusyBees, null), stored.ToRecord());
    }

    // ---- Days in the centre's time zone ----

    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    [Fact]
    public void ADay_RunsFromLocalMidnightToLocalMidnight()
    {
        var (from, until) = AttendanceService.DayInUtc(new DateOnly(2026, 12, 4), Toronto);

        // Eastern Standard Time is UTC-5 in December.
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 5, 0, 0, TimeSpan.Zero), from);
        Assert.Equal(TimeSpan.FromHours(24), until - from);
    }

    [Theory]
    [InlineData(2026, 3, 8, 23)] // Clocks go forward.
    [InlineData(2026, 11, 1, 25)] // Clocks go back.
    public void DaysWhenTheClocksChange(int year, int month, int day, int hours)
    {
        var (from, until) = AttendanceService.DayInUtc(new DateOnly(year, month, day), Toronto);

        Assert.Equal(TimeSpan.FromHours(hours), until - from);
    }

    // ---- The audit log ----

    [Fact]
    public void AuditLog_SaysWhoDidWhatAndWhen()
    {
        var changes = $$$"""
            {"CentreId":{"new":"{{{Guid.NewGuid()}}}"},"ChildId":{"new":"{{{Maya}}}"},"Id":{"new":"{{{Guid.NewGuid()}}}"},
             "Kind":{"new":"ChildCheckedIn"},"Note":{"new":null},"OccurredAtUtc":{"new":"2026-12-04T12:42:00+00:00"},
             "ReceivedAtUtc":{"new":"2026-12-04T12:42:01+00:00"},"RoomId":{"new":"{{{BusyBees}}}"},"StaffMemberId":{"new":null},"UndoesEventId":{"new":null}}
            """;

        var (summary, details) = AuditWords.Describe("AttendanceEvent", AuditAction.Added, changes, currentName: "Maya Santos");

        Assert.Equal("Attendance: Maya Santos checked in", summary);
        Assert.Equal(["Happened: December 4, 2026 at 7:42 AM EST"], details);
    }

    [Fact]
    public void AuditLog_ACheckOut_SaysWhoTheChildWasReleasedTo()
    {
        var checkOut = """{"Kind":{"new":"ChildCheckedOut"},"OccurredAtUtc":{"new":"2026-12-04T21:10:00+00:00"}}""";

        var (summary, details) = AuditWords.Describe("AttendanceEvent", AuditAction.Added, checkOut, "Maya Santos|Ana Santos");
        Assert.Equal("Attendance: Maya Santos checked out", summary);
        Assert.Equal(["Released to: Ana Santos", "Happened: December 4, 2026 at 4:10 PM EST"], details);
        Assert.Equal("Attendance: Maya Santos checked out", AuditWords.Describe("AttendanceEvent", AuditAction.Added, checkOut, "Maya Santos").Summary);
    }

    [Fact]
    public void AuditLog_AbsenceShowsItsNote_AndAnUndoSaysSo()
    {
        var absence = """{"Kind":{"new":"ChildAbsent"},"Note":{"new":"Fever"},"OccurredAtUtc":{"new":"2026-12-04T13:00:00+00:00"}}""";
        var undo = """{"Kind":{"new":"Undone"},"OccurredAtUtc":{"new":"2026-12-04T13:00:00+00:00"}}""";

        var (summary, details) = AuditWords.Describe("AttendanceEvent", AuditAction.Added, absence, "Leo Okafor");
        Assert.Equal("Attendance: Leo Okafor marked absent", summary);
        Assert.Equal(["Happened: December 4, 2026 at 8:00 AM EST", "Note: Fever"], details);
        Assert.Equal("Attendance: an earlier entry undone", AuditWords.Describe("AttendanceEvent", AuditAction.Added, undo, null).Summary);
    }
}
