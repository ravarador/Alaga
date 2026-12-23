using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Schedule;

namespace Alaga.UnitTests;

/// <summary>
/// A centre's day as the office sees it: every room's ratio, from the tablet's own state, how many
/// more children each could take, who is here and who isn't, and what happened last.
/// </summary>
public class CentreTodayTests
{
    private static readonly GuardRules Alberta = GuardRuleBook.ToGuardRules(AlbertaRules.Pack2021, AlbertaRules.Ratios2021);
    private static readonly GuardRules Ontario = GuardRuleBook.ToGuardRules(OntarioRules.Pack2015, OntarioRules.Ratios2015);

    // A Tuesday. Alberta is UTC-6 all year, Toronto UTC-5 in January.
    private static readonly DateOnly Today = new(2027, 1, 12);
    private static DateTimeOffset InCalgary(int hour, int minute = 0) => new(2027, 1, 12, hour + 6, minute, 0, TimeSpan.Zero);
    private static DateTimeOffset InToronto(int hour, int minute = 0) => new(2027, 1, 12, hour + 5, minute, 0, TimeSpan.Zero);

    private static readonly ClassroomRoom Foxes = new(Guid.NewGuid(), "Foxes", AgeGroup.DayCare19MonthsTo2Years, 12, new RestPeriod(new TimeOnly(12, 30), 120));
    private static readonly ClassroomRoom Owls = new(Guid.NewGuid(), "Owls", AgeGroup.DayCare4YearsAndOlder, 20);
    private static readonly ClassroomStaff Hannah = new(Guid.NewGuid(), "Hannah Weiss", AdultKind.Employee, true);
    private static readonly ClassroomStaff Tolu = new(Guid.NewGuid(), "Tolu Bello", AdultKind.Employee, true);
    private static readonly ClassroomStaff Jordan = new(Guid.NewGuid(), "Jordan Lee", AdultKind.Employee, true);
    private static readonly ClassroomStaff Vic = new(Guid.NewGuid(), "Vic Moss", AdultKind.Volunteer, false);

    private static List<ClassroomChild> ChildrenOf(ClassroomRoom room, int count, int months) =>
        Enumerable.Range(1, count).Select(i => new ClassroomChild(Guid.NewGuid(), $"{room.Name} {i:00}", room.Id, Today.AddMonths(-months), [])).ToList();

    private static readonly List<ClassroomChild> Twos = ChildrenOf(Foxes, 12, 28);
    private static readonly List<ClassroomChild> Fours = ChildrenOf(Owls, 6, 54);

    private static AttendanceRecord In(ClassroomChild child, ClassroomRoom room, DateTimeOffset at, bool moved = false) =>
        new(Guid.NewGuid(), moved ? AttendanceKind.ChildMoved : AttendanceKind.ChildCheckedIn, at, at, child.Id, null, room.Id);

    private static AttendanceRecord In(ClassroomStaff staff, ClassroomRoom room, DateTimeOffset at) =>
        new(Guid.NewGuid(), AttendanceKind.StaffSignedIn, at, at, null, staff.Id, room.Id);

    private static AttendanceRecord Child(AttendanceKind kind, ClassroomChild child, DateTimeOffset at) =>
        new(Guid.NewGuid(), kind, at, at, child.Id);

    private static ClassroomDay Calgary(IEnumerable<AttendanceRecord> events, IEnumerable<ReportEntryRecord>? reports = null, IReadOnlyDictionary<Guid, int>? unread = null) =>
        new(Guid.NewGuid(), "Prairie Sky Calgary", Today, "America/Edmonton", new ProgramDay(new TimeOnly(6, 30), new TimeOnly(17, 30)),
            [Foxes, Owls], [.. Twos, .. Fours], [Hannah, Tolu, Jordan, Vic], Alberta, null, [.. events], [.. reports ?? []], Unread: unread);

    private static readonly Dictionary<Guid, ScheduleDay?> NobodyDue = [];

    private static Dictionary<Guid, ScheduleDay?> Due(params (ClassroomChild Child, TimeOnly? At)[] children) =>
        children.ToDictionary(c => c.Child.Id, c => c.At is { } at ? new ScheduleDay(Today.DayOfWeek, at, new TimeOnly(17, 0)) : null);

    private static int RoomFor(ClassroomDay day, ClassroomRoom room, DateTimeOffset at) => new ClassroomState(day).RoomFor(room, at);

    [Fact]
    public void RoomFor_CountsUpToTheRatioOfTheStaffInTheRoom()
    {
        // One educator for six children from 19 months to under 3 years (Alta. Reg. 143/2008, Schedule 1, s. 27(1)).
        Assert.Equal(0, RoomFor(Calgary([]), Foxes, InCalgary(9)));
        Assert.Equal(6, RoomFor(Calgary([In(Hannah, Foxes, InCalgary(8))]), Foxes, InCalgary(9)));
        Assert.Equal(1, RoomFor(Calgary([In(Hannah, Foxes, InCalgary(8)), .. Twos.Take(5).Select(c => In(c, Foxes, InCalgary(8)))]), Foxes, InCalgary(9)));
        Assert.Equal(0, RoomFor(Calgary([In(Hannah, Foxes, InCalgary(8)), .. Twos.Take(6).Select(c => In(c, Foxes, InCalgary(8)))]), Foxes, InCalgary(9)));
        // A second educator, and a volunteer, who doesn't count.
        Assert.Equal(6, RoomFor(Calgary([In(Hannah, Foxes, InCalgary(8)), In(Tolu, Foxes, InCalgary(8)), .. Twos.Take(6).Select(c => In(c, Foxes, InCalgary(8)))]), Foxes, InCalgary(9)));
        Assert.Equal(0, RoomFor(Calgary([In(Hannah, Foxes, InCalgary(8)), In(Vic, Foxes, InCalgary(8)), .. Twos.Take(6).Select(c => In(c, Foxes, InCalgary(8)))]), Foxes, InCalgary(9)));
    }

    [Fact]
    public void RoomFor_IsNoneInARoomOverRatio_AndNeverMoreThanItsLicence()
    {
        Assert.Equal(0, RoomFor(Calgary([In(Hannah, Foxes, InCalgary(8)), .. Twos.Take(7).Select(c => In(c, Foxes, InCalgary(8)))]), Foxes, InCalgary(9)));

        // Three educators could have eighteen, but the largest group is twelve; and a room licensed for eight takes eight.
        AttendanceRecord[] three = [In(Hannah, Foxes, InCalgary(8)), In(Tolu, Foxes, InCalgary(8)), In(Jordan, Foxes, InCalgary(8))];
        Assert.Equal(12, RoomFor(Calgary(three), Foxes, InCalgary(9)));
        var small = Foxes with { LicensedCapacity = 8 };
        Assert.Equal(8, RoomFor(Calgary(three) with { Rooms = [small, Owls] }, small, InCalgary(9)));
    }

    [Fact]
    public void RoomFor_CountsAnArrivalAsAwake_SoTheRestRatioMakesNoRoom()
    {
        // Eight asleep with one educator is within the rest ratio, and one more child, up, would end it (Schedule 1, s. 27(2)).
        AttendanceRecord[] events = [In(Hannah, Foxes, InCalgary(8)), .. Twos.Take(8).Select(c => In(c, Foxes, InCalgary(8)))];
        var naps = Twos.Take(8).Select(c => new ReportEntryRecord(Guid.NewGuid(), c.Id, ReportEntryKind.Nap, InCalgary(12, 40), InCalgary(12, 40), StartedAtUtc: InCalgary(12, 40)));
        var day = Calgary(events, naps);

        var room = CentreToday.Of(day, NobodyDue, [], InCalgary(13)).Rooms[0];

        Assert.Equal((RoomState.Ok, true, 0), (room.Verdict.State, room.Verdict.IsReduced, room.RoomFor));
        Assert.Equal("Within ratio, no room for another child", room.State);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void RoomFor_AgreesWithTheGuard_InOntarioToo(int educators)
    {
        var bees = new ClassroomRoom(Guid.NewGuid(), "Busy Bees", AgeGroup.Toddler, 15);
        var toddlers = ChildrenOf(bees, 16, 24);
        ClassroomStaff[] staff = [Hannah, Tolu, Jordan];
        ClassroomState With(int children) => new(new ClassroomDay(
            Guid.NewGuid(), "Sunrise", Today, "America/Toronto", new ProgramDay(new TimeOnly(7, 0), new TimeOnly(18, 0)), [bees], toddlers, staff, Ontario, null,
            [.. staff.Take(educators).Select(s => In(s, bees, InToronto(8))), .. toddlers.Take(children).Select(c => In(c, bees, InToronto(9)))]));

        // At 10, past the arrival window, a toddler room runs at 1:5 (O. Reg. 137/15, Schedule 1).
        for (var children = 0; children <= 15; children++)
        {
            var more = With(children).RoomFor(bees, InToronto(10));
            Assert.Equal(Math.Max(0, (educators * 5) - children), more);
            if (With(children).Verdict(bees, InToronto(10)).State != RoomState.Over)
            {
                Assert.NotEqual(RoomState.Over, With(children + more).Verdict(bees, InToronto(10)).State);
                Assert.Equal(RoomState.Over, With(children + more + 1).Verdict(bees, InToronto(10)).State);
            }
        }
    }

    [Fact]
    public void EachRoom_HasTheTabletsVerdict_ItsRuleAndItsState()
    {
        var day = Calgary([
            In(Hannah, Foxes, InCalgary(8)), .. Twos.Take(7).Select(c => In(c, Foxes, InCalgary(8, 30))),
            In(Tolu, Owls, InCalgary(8)), .. Fours.Take(2).Select(c => In(c, Owls, InCalgary(8, 40)))]);

        var today = CentreToday.Of(day, NobodyDue, [], InCalgary(8, 52));

        var tablet = new ClassroomState(day);
        Assert.Equal(["Foxes", "Owls"], today.Rooms.Select(r => r.Name));
        Assert.All(today.Rooms, r => Assert.Equal(tablet.Verdict(day.Rooms.Single(x => x.Id == r.Id), InCalgary(8, 52)).Findings, r.Verdict.Findings));
        Assert.Equal(["Over ratio", "Within ratio, room for 8 more"], today.Rooms.Select(r => r.State));
        Assert.Equal(["19 months to under 3 years: ratio 1:6, groups of up to 12", "4 years and older: ratio 1:10, groups of up to 20"], today.Rooms.Select(r => r.Rule));
        Assert.Equal("Foxes needs 2 staff for 7 children; 1 signed in.", Assert.Single(today.Rooms[0].Verdict.Findings).Message);
        Assert.Equal("1 of 2 rooms over ratio", today.RoomsText);
        Assert.Equal(["Foxes"], today.RoomsOver.Select(r => r.Name));

        var later = CentreToday.Of(day with { Events = [.. day.Events, In(Jordan, Foxes, InCalgary(8, 54))] }, NobodyDue, [], InCalgary(8, 55));
        Assert.Equal(("All 2 rooms within ratio", "Within ratio, room for 5 more"), (later.RoomsText, later.Rooms[0].State));
        Assert.Empty(later.RoomsOver);
    }

    [Fact]
    public void ARoomWithNobodyInIt_SaysSo_AndAFullOneIsAtTheLimit()
    {
        var day = Calgary([In(Hannah, Foxes, InCalgary(8)), .. Twos.Take(6).Select(c => In(c, Foxes, InCalgary(8, 30)))]);

        Assert.Equal(["At the limit", "Nobody here now"], CentreToday.Of(day, NobodyDue, [], InCalgary(9)).Rooms.Select(r => r.State));
    }

    [Fact]
    public void EveryChild_IsCountedOnce_ByWhereTheyAre()
    {
        var day = Calgary([
            In(Hannah, Foxes, InCalgary(8)), In(Tolu, Owls, InCalgary(8)),
            In(Twos[0], Foxes, InCalgary(8, 5)), In(Twos[1], Foxes, InCalgary(8, 10)), In(Twos[1], Owls, InCalgary(9), moved: true),
            Child(AttendanceKind.ChildAbsent, Twos[2], InCalgary(8, 15)),
            In(Twos[3], Foxes, InCalgary(8, 20)), Child(AttendanceKind.ChildCheckedOut, Twos[3], InCalgary(11))]);
        // One should be here since 9:00, one hasn't a time, and one comes after lunch. The rest of the centre isn't expected.
        var due = Due((Twos[0], new TimeOnly(8, 0)), (Twos[2], null), (Twos[4], new TimeOnly(9, 0)), (Twos[5], null), (Fours[0], new TimeOnly(12, 30)));

        var today = CentreToday.Of(day, due, [], InCalgary(11, 30));

        Assert.Equal("2 of 7 children in", today.InText);
        Assert.Equal("2 not here yet, 1 due later, 1 absent, 1 gone home", today.OthersText);
        Assert.Equal(["Foxes 01"], today.Rooms[0].Here.Select(c => c.Name));
        Assert.Equal(
            [("Foxes 02", Whereabouts.Here), ("Foxes 05", Whereabouts.NotHereYet), ("Foxes 06", Whereabouts.NotHereYet), ("Foxes 03", Whereabouts.Absent), ("Foxes 04", Whereabouts.GoneHome)],
            today.Rooms[0].Others.Select(c => (c.Name, c.Where)));
        // The child who moved is in the room they moved to, since then.
        Assert.Equal(("Foxes 02", InCalgary(9)), (Assert.Single(today.Rooms[1].Here).Name, today.Rooms[1].Here[0].SinceUtc));
        Assert.Equal(("Owls 01", new TimeOnly(12, 30)), (Assert.Single(today.Rooms[1].Others).Name, today.Rooms[1].Others[0].DueAt));

        // At half past twelve the last one is due.
        Assert.Equal("3 not here yet, 1 absent, 1 gone home", CentreToday.Of(day, due, [], InCalgary(12, 30)).OthersText);
        Assert.Null(CentreToday.Of(Calgary([In(Twos[0], Foxes, InCalgary(8))]), Due((Twos[0], null)), [], InCalgary(9)).OthersText);

        // A day nobody is due says so, until somebody comes.
        Assert.Equal("No children expected today", CentreToday.Of(Calgary([]), NobodyDue, [], InCalgary(9)).InText);
        Assert.Equal("1 of 1 children in", CentreToday.Of(Calgary([In(Twos[0], Foxes, InCalgary(8))]), NobodyDue, [], InCalgary(9)).InText);
    }

    [Fact]
    public void AChildWhoComesBeforeAndAfterSchool_IsAtSchoolBetweenTheTwo_AndThenDueBack()
    {
        // Alberta plan, tasks 18 and 19. The first left for school, the second was picked up, and the third hasn't come today.
        var due = Fours.Take(3).ToDictionary(c => c.Id, _ => (ScheduleDay?)new ScheduleDay(Today.DayOfWeek, new(7, 15), new(8, 30), new(15, 15), new(17, 30)));
        AttendanceRecord[] morning =
        [
            In(Tolu, Owls, InCalgary(7)), In(Fours[0], Owls, InCalgary(7, 20)), In(Fours[1], Owls, InCalgary(7, 25)),
            Child(AttendanceKind.ChildCheckedOut, Fours[0], InCalgary(8, 21)) with { LeftFor = LeavingFor.School },
            Child(AttendanceKind.ChildCheckedOut, Fours[1], InCalgary(8, 5)),
        ];
        static (string? Others, string[] Status) At(DateTimeOffset now, Dictionary<Guid, ScheduleDay?> due, params AttendanceRecord[] events)
        {
            var today = CentreToday.Of(Calgary(events), due, [], now);
            var owls = today.Rooms[1];
            return (today.OthersText, [.. owls.Here.Concat(owls.Others).OrderBy(c => c.Name).Select(c => today.StatusOf(c, owls))]);
        }

        Assert.Equal("3 due later", At(InCalgary(7), due).Others);
        var (others, status) = At(InCalgary(7, 30), due, morning[..3]);
        Assert.Equal("1 not here yet", others);
        Assert.Equal(["Here since 7:20 AM", "Here since 7:25 AM", "Not here yet, usually comes at 7:15 AM"], status);

        (others, status) = At(InCalgary(12), due, morning);
        Assert.Equal("2 due later, 1 left for school", others);
        Assert.Equal(["Left for school at 8:21 AM, usually back at 3:15 PM", "Left at 8:05 AM, usually back at 3:15 PM", "Not here yet, usually comes at 3:15 PM"], status);

        (others, status) = At(InCalgary(15, 15), due, morning);
        Assert.Equal("3 not here yet", others);
        Assert.Equal(["Not back yet, usually comes at 3:15 PM", "Not back yet, usually comes at 3:15 PM", "Not here yet, usually comes at 3:15 PM"], status);

        // Back after school, then gone for the day: one with her mother, one on his own.
        AttendanceRecord[] day =
        [
            .. morning, In(Fours[0], Owls, InCalgary(15, 20)), In(Fours[1], Owls, InCalgary(15, 21)),
            Child(AttendanceKind.ChildCheckedOut, Fours[0], InCalgary(17)), Child(AttendanceKind.ChildCheckedOut, Fours[1], InCalgary(17, 30)) with { LeftFor = LeavingFor.Home },
        ];
        Assert.Equal((null, "Here since 3:20 PM"), (At(InCalgary(16), due.Take(2).ToDictionary(), day[..^2]).Others, At(InCalgary(16), due, day[..^2]).Status[0]));
        (others, status) = At(InCalgary(17, 40), due, day);
        Assert.Equal("1 not here yet, 2 gone home", others);
        Assert.Equal(["Gone home at 5:00 PM", "Left on their own at 5:30 PM", "Not here yet, usually comes at 3:15 PM"], status);
    }

    [Fact]
    public void WhatFamiliesSaid_MakesAChildAbsentOrDueLater_AndTheOthersAreListedToFindOutAbout()
    {
        // Gaps in the plan, task 2. At 9:10, five of the twos should have been here since 8:30.
        AttendanceNoticeRecord Said(int two, AttendanceNoticeKind kind, int hour = 7) => new(Guid.NewGuid(), Twos[two].Id, kind, Today, Today)
        {
            ToldBy = "Ana Santos", Heard = HeardBy.FamilyPage, RecordedAtUtc = InCalgary(hour), RecordedBy = "Ana Santos",
        };
        var due = Due([.. Enumerable.Range(0, 6).Select(i => (Twos[i], (TimeOnly?)new TimeOnly(8, 30)))]);
        var day = Calgary([In(Hannah, Foxes, InCalgary(8)), In(Twos[5], Foxes, InCalgary(8, 20)), Child(AttendanceKind.ChildAbsent, Twos[4], InCalgary(8, 15))]) with
        {
            Notices =
            [
                Said(0, AttendanceNoticeKind.Away) with { Reason = AwayReason.Vacation },
                Said(1, AttendanceNoticeKind.Late) with { At = new(10, 0) },
                Said(2, AttendanceNoticeKind.NoAnswer, 9) with { At = new(9, 2), ToldBy = null, Heard = null },
                Said(4, AttendanceNoticeKind.Late, 9) with { At = new(11, 0) },
                Said(5, AttendanceNoticeKind.Pickup) with { At = new(15, 0) },
                // Someone who isn't expected today, and one who comes although it isn't her usual day.
                Said(6, AttendanceNoticeKind.Away) with { Reason = AwayReason.Sick },
                Said(7, AttendanceNoticeKind.Late) with { At = new(9, 30) },
            ],
        };

        var today = CentreToday.Of(day, due, [], InCalgary(9, 10));

        Assert.Equal(("1 of 7 children in", "2 not here yet, 3 due later, 1 absent"), (today.InText, today.OthersText));
        var foxes = today.Rooms[0];
        Assert.Equal(
            ["Away today", "Not here yet, coming at about 10:00 AM", "Not here yet, usually comes at 8:30 AM", "Not here yet, usually comes at 8:30 AM", "Not here yet, coming at about 11:00 AM", "Here since 8:20 AM",
                "Not here yet, coming at about 9:30 AM"],
            foxes.Here.Concat(foxes.Others).OrderBy(c => c.Name).Select(c => today.StatusOf(c, foxes)));
        // One was called about at 9:02, so only the other is to find out about now.
        Assert.Equal([("Foxes 04", "No word yet: usually comes at 8:30 AM")], today.ToFindOut.Select(c => (c.Name, c.ToFindOut!)));
        Assert.Equal([AttendanceNoticeKind.Pickup], foxes.Here.Single().Said.Select(n => n.Kind));

        // Later in the day, the one who said 10:00 hasn't come either, and nobody has come for the one who was to go at 3:00.
        var later = CentreToday.Of(day, due, [], InCalgary(15, 40));
        Assert.Equal(
            [("Foxes 02", "Not here yet: should have come at about 10:00 AM"), ("Foxes 03", "No word yet: usually comes at 8:30 AM"), ("Foxes 04", "No word yet: usually comes at 8:30 AM"),
                ("Foxes 05", "Not here yet: should have come at about 11:00 AM"), ("Foxes 06", "Still here: should have been picked up at about 3:00 PM"),
                ("Foxes 08", "Not here yet: should have come at about 9:30 AM")],
            later.ToFindOut.Select(c => (c.Name, c.ToFindOut!)));
    }

    [Fact]
    public void AChildWhoLeftForSchool_AndIsNotDueBack_StaysLeftForSchool()
    {
        var left = Child(AttendanceKind.ChildCheckedOut, Fours[0], InCalgary(8, 21)) with { LeftFor = LeavingFor.School };
        var today = CentreToday.Of(Calgary([In(Tolu, Owls, InCalgary(7)), In(Fours[0], Owls, InCalgary(7, 20)), left]), Due((Fours[0], new TimeOnly(7, 15))), [], InCalgary(16));

        Assert.Equal(("0 of 1 children in", "1 left for school"), (today.InText, today.OthersText));
        Assert.Equal("Left for school at 8:21 AM", today.StatusOf(Assert.Single(today.Rooms[1].Others), today.Rooms[1]));
        Assert.Equal(["Owls 01 left for school", "Owls 01 checked in to Owls", "Tolu Bello signed in to Owls"], today.Latest.Select(l => l.Text));
    }

    [Fact]
    public void AChildAParentCheckedIn_SaysWhichParent_InTheRoomAndInWhatHappenedLast()
    {
        // Gaps in the plan, task 3: at the door, on their own phone.
        AttendanceRecord[] events =
        [
            In(Hannah, Foxes, InCalgary(8)),
            In(Twos[0], Foxes, InCalgary(8, 5)) with { ByParent = "Petra Novak" },
            In(Twos[1], Foxes, InCalgary(8, 10)),
            In(Twos[2], Foxes, InCalgary(8, 15)) with { ByParent = "Omar Haddad" },
            Child(AttendanceKind.ChildCheckedOut, Twos[2], InCalgary(12)) with { ByParent = "Omar Haddad" },
        ];

        var today = CentreToday.Of(Calgary(events), Due((Twos[0], null), (Twos[1], null), (Twos[2], null)), [], InCalgary(12, 30));

        var foxes = today.Rooms[0];
        Assert.Equal(
            ["Here since 8:05 AM, checked in by Petra Novak", "Here since 8:10 AM", "Gone home at 12:00 PM, checked out by Omar Haddad"],
            foxes.Here.Concat(foxes.Others).OrderBy(c => c.Name).Select(c => today.StatusOf(c, foxes)));
        Assert.Equal(
            ["Foxes 03 checked out by Omar Haddad", "Foxes 03 checked in to Foxes by Omar Haddad", "Foxes 02 checked in to Foxes", "Foxes 01 checked in to Foxes by Petra Novak"],
            today.Latest.Select(l => l.Text).Take(4));
    }

    [Fact]
    public void ChildrenAreExpected_OnTheDaysOfTheirUsualWeek_OrOnWeekdaysWithoutOne()
    {
        static UsualWeekRow Week(DateOnly from, params DayOfWeek[] days) =>
            new(Guid.NewGuid(), from, days.Select(d => new ScheduleDay(d, new TimeOnly(8, 30), new TimeOnly(16, 0))).ToList(), DateTimeOffset.UnixEpoch, "Demo Director");
        var (tuesdays, mondays, none, startsNextWeek, startedToday, weekFromFriday) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        (Guid, DateOnly?, Guid?)[] children =
            [(tuesdays, null, Foxes.Id), (mondays, null, Foxes.Id), (none, null, Owls.Id), (startsNextWeek, Today.AddDays(7), Foxes.Id), (startedToday, Today, Foxes.Id), (weekFromFriday, null, null)];
        var weeks = new Dictionary<Guid, List<UsualWeekRow>>
        {
            [tuesdays] = [Week(Today.AddDays(-30), DayOfWeek.Tuesday, DayOfWeek.Saturday)],
            [mondays] = [Week(Today.AddDays(-30), DayOfWeek.Monday)],
            [startsNextWeek] = [Week(Today.AddDays(7), DayOfWeek.Tuesday)],
            [weekFromFriday] = [Week(Today.AddDays(3), DayOfWeek.Friday)],
        };

        var tuesday = CentreToday.Expected(children, weeks, Today, CentreCalendar.Empty);
        Assert.Equal(new ScheduleDay(DayOfWeek.Tuesday, new TimeOnly(8, 30), new TimeOnly(16, 0)), tuesday[tuesdays]);
        Assert.Equal([tuesdays, none, startedToday, weekFromFriday], tuesday.Keys);
        Assert.All([none, startedToday, weekFromFriday], id => Assert.Null(tuesday[id]));

        // On a Saturday, only the child whose week says so.
        Assert.Equal([tuesdays], CentreToday.Expected(children, weeks, Today.AddDays(4), CentreCalendar.Empty).Keys);
    }

    [Fact]
    public void NobodyIsExpected_InARoomThatIsClosed_AndUntilTheClosingWhereTheDayEndsEarly()
    {
        var (fox, owl, homework) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var weeks = new Dictionary<Guid, List<UsualWeekRow>>
        {
            [fox] = [new(Guid.NewGuid(), Today.AddDays(-30), [new(DayOfWeek.Tuesday, new(8, 30), new(16, 0))], DateTimeOffset.UnixEpoch, "Demo Director")],
            [homework] = [new(Guid.NewGuid(), Today.AddDays(-30), [new(DayOfWeek.Tuesday, new(7, 0), new(8, 30), new(15, 0), new(17, 30))], DateTimeOffset.UnixEpoch, "Demo Director")],
        };
        CentreCalendar Calendar(CalendarKind kind, TimeOnly? endsAt = null, params Guid[] rooms) => new([new(Guid.NewGuid(), kind, Today, Today, "Why", EndsAt: endsAt, RoomIds: rooms)]);
        IReadOnlyDictionary<Guid, ScheduleDay?> Expected(CentreCalendar calendar) => CentreToday.Expected([(fox, null, Foxes.Id), (owl, null, Owls.Id), (homework, null, Foxes.Id)], weeks, Today, calendar);

        Assert.Empty(Expected(Calendar(CalendarKind.Closed)));
        Assert.Equal([owl], Expected(Calendar(CalendarKind.Closed, null, Foxes.Id)).Keys);
        var early = Expected(Calendar(CalendarKind.ClosesEarly, new(13, 0)));
        Assert.Equal([fox, owl, homework], early.Keys);
        Assert.Equal(new ScheduleDay(DayOfWeek.Tuesday, new(8, 30), new(13, 0)), early[fox]);
        Assert.Equal(new ScheduleDay(DayOfWeek.Tuesday, new(7, 0), new(8, 30)), early[homework]);
        // Without school the child who comes twice comes once, for the whole day.
        Assert.Equal(new ScheduleDay(DayOfWeek.Tuesday, new(7, 0), new(17, 30)), Expected(Calendar(CalendarKind.NoSchool))[homework]);
    }

    [Fact]
    public void StaffOnTheClock_WhoAreInNoRoom_CouldGoToOne()
    {
        var cook = new OnTheClock(Guid.NewGuid(), "Remy Cook", ClockState.In, InCalgary(7));
        OnTheClock[] onTheClock = [new(Hannah.Id, Hannah.Name, ClockState.In, InCalgary(7)), new(Jordan.Id, Jordan.Name, ClockState.OnBreak, InCalgary(9)), cook];
        var day = Calgary([In(Hannah, Foxes, InCalgary(8)), In(Tolu, Owls, InCalgary(8)), new(Guid.NewGuid(), AttendanceKind.StaffSignedOut, InCalgary(9), InCalgary(9), null, Tolu.Id)]);

        // Hannah is in a room, Tolu never clocked in, and a cook never signs in to a room.
        Assert.Equal(["Jordan Lee"], CentreToday.Of(day, NobodyDue, onTheClock, InCalgary(9, 30)).NotInARoom.Select(s => s.FullName));
    }

    [Fact]
    public void TheCentreAsAWhole_NeedsASecondAdult_FromSevenChildren()
    {
        var day = Calgary([In(Hannah, Owls, InCalgary(8)), .. Fours.Select(c => In(c, Owls, InCalgary(8, 30))), In(Twos[0], Owls, InCalgary(8, 31))]);

        var today = CentreToday.Of(day, NobodyDue, [], InCalgary(9));

        Assert.Equal("Within ratio, room for 3 more", today.Rooms[1].State);
        Assert.StartsWith("The centre needs at least 2 adult staff members on duty for 7 children; 1 is here.", Assert.Single(today.CentreFindings, f => f.Rule == "R6").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLatest_ComesNewestFirst_WithoutWhatWasUndone()
    {
        var mistake = In(Twos[3], Owls, InCalgary(8, 40));
        var day = Calgary([
            In(Hannah, Foxes, InCalgary(8)), In(Twos[0], Foxes, InCalgary(8, 5)), mistake,
            new(Guid.NewGuid(), AttendanceKind.Undone, InCalgary(8, 41), InCalgary(8, 41), UndoesEventId: mistake.Id),
            Child(AttendanceKind.ChildAbsent, Twos[1], InCalgary(8, 45)), In(Twos[0], Owls, InCalgary(8, 50), moved: true), Child(AttendanceKind.ChildCheckedOut, Twos[0], InCalgary(8, 55)),
            // A child who has left the centre since.
            new(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, InCalgary(8, 56), InCalgary(8, 56), Guid.NewGuid(), null, Owls.Id)]);

        var today = CentreToday.Of(day, NobodyDue, [], InCalgary(9));

        Assert.Equal(
            ["Foxes 01 checked out", "Foxes 01 moved to Owls", "Foxes 02 marked absent", "Foxes 01 checked in to Foxes", "Hannah Weiss signed in to Foxes"],
            today.Latest.Select(l => l.Text));
        Assert.Equal(InCalgary(8, 55), today.Latest[0].AtUtc);

        var busy = Calgary(Twos.Select((c, i) => In(c, Foxes, InCalgary(8, i))));
        Assert.Equal(Enumerable.Range(3, 10).Reverse().Select(i => $"Foxes {i:00} checked in to Foxes"), CentreToday.Of(busy, NobodyDue, [], InCalgary(9)).Latest.Select(l => l.Text));
    }

    [Fact]
    public void ReportEntries_CountACorrectionOnce_AndUnreadMessagesNameTheChild()
    {
        var lunch = new ReportEntryRecord(Guid.NewGuid(), Twos[0].Id, ReportEntryKind.Note, InCalgary(12), InCalgary(12), Text: "Ate well");
        ReportEntryRecord[] entries =
        [
            lunch, lunch with { Id = Guid.NewGuid(), ReplacesEntryId = lunch.Id, OccurredAtUtc = InCalgary(12, 5), ReceivedAtUtc = InCalgary(12, 5), Text = "Ate everything" },
            new(Guid.NewGuid(), Twos[1].Id, ReportEntryKind.Note, InCalgary(12), InCalgary(12), Text: "Sang"),
        ];
        var today = CentreToday.Of(Calgary([], entries, new Dictionary<Guid, int> { [Fours[0].Id] = 2, [Twos[4].Id] = 1, [Guid.NewGuid()] = 3 }), NobodyDue, [], InCalgary(13));

        Assert.Equal(2, today.ReportEntries);
        Assert.Equal([("Foxes 05", 1), ("Owls 01", 2)], today.Unread.Select(u => (u.ChildName, u.Count)));
    }

    [Fact]
    public void ACentreWithNoRooms_SaysSo_AndOneRoomIsNotAll()
    {
        Assert.Equal("No rooms yet", CentreToday.Of(Calgary([]) with { Rooms = [] }, NobodyDue, [], InCalgary(9)).RoomsText);
        Assert.Equal("Its room is within ratio", CentreToday.Of(Calgary([]) with { Rooms = [Owls] }, NobodyDue, [], InCalgary(9)).RoomsText);
    }
}

/// <summary>What keeps an open office page about a centre's day up to date.</summary>
public class CentreWatchTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>A clock whose timers fire only when the test says so.</summary>
    private sealed class HandTimers : TimeProvider
    {
        public List<(Action Fire, TimeSpan Every)> Timers { get; } = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Timer(() => Timers.RemoveAll(t => t.Every == period));
            Timers.Add((() => callback(state), period));
            return timer;
        }

        private sealed class Timer(Action stop) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose() => stop();

            public ValueTask DisposeAsync()
            {
                stop();
                return ValueTask.CompletedTask;
            }
        }
    }

    /// <summary>One thing at a time, in order, as a page's own turn runs it.</summary>
    private sealed class Page
    {
        private readonly TaskScheduler turns = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;

        public Task Run(Func<Task> work) => Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.None, turns).Unwrap();
    }

    [Fact]
    public async Task ItLoadsAgain_WhenSomethingChanges_AndEveryHalfMinute()
    {
        var (changes, time, centre, page) = (new ClassroomChanges(), new HandTimers(), Guid.NewGuid(), new Page());
        var loads = new SemaphoreSlim(0);
        using var watch = new CentreWatch(changes, time, centre, page.Run, () => { loads.Release(); return Task.CompletedTask; });

        changes.Publish(centre);
        Assert.True(await loads.WaitAsync(Wait));

        var tick = Assert.Single(time.Timers);
        Assert.Equal(TimeSpan.FromSeconds(30), tick.Every);
        tick.Fire();
        Assert.True(await loads.WaitAsync(Wait));

        changes.Publish(Guid.NewGuid());
        Assert.False(await loads.WaitAsync(TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public async Task ManyChangesDuringALoad_BringOneMore_NotOneEach()
    {
        var (changes, centre, page) = (new ClassroomChanges(), Guid.NewGuid(), new Page());
        var (started, finish, count) = (new SemaphoreSlim(0), new SemaphoreSlim(0), 0);
        var heard = new SemaphoreSlim(0);
        Task OnPage(Func<Task> work) => page.Run(() =>
        {
            var run = work();
            heard.Release();
            return run;
        });
        using var watch = new CentreWatch(changes, new HandTimers(), centre, OnPage, async () =>
        {
            Interlocked.Increment(ref count);
            started.Release();
            await finish.WaitAsync(Wait);
        });

        // A group of twenty is checked in while the page loads for the first of them.
        changes.Publish(centre);
        Assert.True(await started.WaitAsync(Wait));
        for (var i = 0; i < 19; i++)
        {
            changes.Publish(centre);
        }
        // The page has heard of all twenty before its load ends, however slow this machine is.
        for (var i = 0; i < 20; i++)
        {
            Assert.True(await heard.WaitAsync(Wait));
        }
        Assert.Equal(1, count);

        finish.Release();
        Assert.True(await started.WaitAsync(Wait));
        finish.Release();
        Assert.False(await started.WaitAsync(TimeSpan.FromMilliseconds(100)));
        Assert.Equal(2, count);
    }

    [Fact]
    public async Task ALoadThatFails_IsTriedAgain_AndAClosedPageLoadsNothing()
    {
        var (changes, time, centre, page) = (new ClassroomChanges(), new HandTimers(), Guid.NewGuid(), new Page());
        var loads = new SemaphoreSlim(0);
        var watch = new CentreWatch(changes, time, centre, page.Run, () => { loads.Release(); throw new InvalidOperationException("The database is restarting."); });
        var tick = Assert.Single(time.Timers);

        tick.Fire();
        Assert.True(await loads.WaitAsync(Wait));
        tick.Fire();
        Assert.True(await loads.WaitAsync(Wait));

        watch.Dispose();
        Assert.Empty(time.Timers);
        Assert.Equal(0, changes.WatcherCount(centre));
        // A tick already on its way when the page closed.
        tick.Fire();
        Assert.False(await loads.WaitAsync(TimeSpan.FromMilliseconds(100)));
    }
}
