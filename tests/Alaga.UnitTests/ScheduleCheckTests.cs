using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Web.Children;
using Alaga.Web.Localization;
using Alaga.Web.Schedule;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 3.4, task 3: the schedule's ratio check, with the 2015 Ontario pack. Toddlers are 1:5
/// (reduced to 1:8 in the first 90 minutes and the last hour of a long program), infants 3:10;
/// two adults are needed on the premises from 6 children who aren't infants.
/// </summary>
public class ScheduleCheckTests
{
    private static readonly GuardRules Ontario = GuardRuleBook.ToGuardRules(OntarioRules.Pack2015, OntarioRules.Ratios2015);

    private static readonly ProgramDay SevenToSix = new(new TimeOnly(7, 0), new TimeOnly(18, 0));

    // Monday, December 7, 2026.
    private static readonly DateOnly Monday = new(2026, 12, 7);

    private static readonly CheckRoom Bees = new(Guid.NewGuid(), "Busy Bees", AgeGroup.Toddler, 15, null);

    private static readonly CheckRoom Steps = new(Guid.NewGuid(), "Tiny Steps", AgeGroup.Infant, 10, null);

    private static CheckChild Toddler(string name, string arrives, string leaves, DateOnly? start = null) =>
        Child(name, Bees, Monday.AddMonths(-24), arrives, leaves, start);

    private static CheckChild Child(string name, CheckRoom room, DateOnly born, string arrives, string leaves, DateOnly? start = null) =>
        new(name, room.Id, born, start,
            [new UsualWeekRow(Guid.NewGuid(), Monday.AddMonths(-6),
                UsualWeekRules.Week.Take(5).Select(d => new ScheduleDay(d, TimeOnly.Parse(arrives), TimeOnly.Parse(leaves))).ToList(),
                DateTimeOffset.UnixEpoch, "Test")]);

    private static CheckShift Shift(string name, CheckRoom? room, string starts, string ends, StaffKind kind = StaffKind.Employee) =>
        new(name, kind, true, room?.Id, Monday, TimeOnly.Parse(starts), TimeOnly.Parse(ends));

    [Fact]
    public void SixToddlers_WithOneEducator_BreakTheRatio_UntilASecondArrives()
    {
        var children = Enumerable.Range(1, 6).Select(i => Toddler($"Toddler {i}", "10:00", "14:00")).ToList();
        CheckShift[] shifts = [Shift("Grace", Bees, "07:00", "15:00"), Shift("Liam", Bees, "11:00", "17:00")];

        var day = ScheduleCheck.Check(Monday, SevenToSix, [Bees], children, shifts, Ontario);
        var hours = day.Rooms.Single().Hours;
        Assert.Equal(11, hours.Count);
        Assert.Equal(["7 AM", "8 AM", "9 AM", "10 AM", "11 AM", "12 PM", "1 PM", "2 PM", "3 PM", "4 PM", "5 PM"], hours.Select(h => h.Label));
        var ten = hours[3];
        Assert.Equal((6, 1, 2), (ten.Children, ten.CountingStaff, ten.StaffRequired));
        Assert.Equal("At 10:00 AM: Busy Bees needs 2 staff for 6 children; 1 scheduled.", ten.Problem);
        Assert.Equal([false, false, false, true, false, false, false, false, false, false, false], hours.Select(h => h.Breaks));
        // Six children who aren't infants need two adults on the premises, so 10 AM breaks that too.
        Assert.Equal(["10 AM"], day.Premises.Where(h => h.Breaks).Select(h => h.Label));
        Assert.Equal("At 10:00 AM: The centre needs at least 2 adults on the premises for 6 children; 1 is scheduled.", day.Premises[3].Problem);
        Assert.True(day.Breaks);
    }

    [Fact]
    public void ChildrenWhoComeBeforeAndAfterSchool_AreCountedOnBothVisits_AndNotBetweenThem()
    {
        // Alberta plan, task 19.
        var children = Enumerable.Range(1, 3).Select(i => Toddler($"Toddler {i}", "07:00", "09:00"))
            .Select(c => c with { Weeks = [c.Weeks[0] with { Days = [.. c.Weeks[0].Days.Select(d => d with { Returns = new(15, 0), LeavesAgain = new(17, 0) })] }] })
            .ToList();

        var hours = ScheduleCheck.Check(Monday, SevenToSix, [Bees], children, [Shift("Grace", Bees, "07:00", "18:00")], Ontario).Rooms.Single().Hours;

        Assert.Equal([3, 3, 0, 0, 0, 0, 0, 0, 3, 3, 0], hours.Select(h => h.Children));
    }

    [Fact]
    public void AChildWhoseFamilySaysTheyreAway_IsNotExpectedThatDay()
    {
        // Gaps in the plan, task 2.
        var children = Enumerable.Range(1, 6).Select(i => Toddler($"Toddler {i}", "10:00", "14:00")).ToList();
        children[0] = children[0] with { Away = new HashSet<DateOnly> { Monday, Monday.AddDays(-1) } };
        CheckShift[] shifts = [Shift("Grace", Bees, "07:00", "15:00")];

        var hours = ScheduleCheck.Check(Monday, SevenToSix, [Bees], children, shifts, Ontario).Rooms.Single().Hours;
        Assert.Equal((5, false), (hours[3].Children, hours[3].Breaks));
        Assert.Equal(6, ScheduleCheck.Check(Monday.AddDays(1), SevenToSix, [Bees], children, [], Ontario).Rooms.Single().Hours[3].Children);

        // The page names the child with the days they would have come: not the Sunday, nor a day before their first.
        var week = Enumerable.Range(-1, 7).Select(Monday.AddDays).ToList();
        Assert.Equal([Monday], children[0].AwayOn(week));
        Assert.Empty((children[0] with { StartDate = Monday.AddDays(1) }).AwayOn(week));
        Assert.Empty(children[1].AwayOn(week));
    }

    [Fact]
    public void ADayInTheCalendar_ChangesWhoIsExpected()
    {
        // Gaps in the plan, task 7.
        var children = Enumerable.Range(1, 6).Select(i => Toddler($"Toddler {i}", "10:00", "14:00")).ToList();
        CentreCalendar Calendar(CalendarKind kind, TimeOnly? endsAt = null, CheckRoom? room = null) =>
            new([new(Guid.NewGuid(), kind, Monday, Monday, "Why", EndsAt: endsAt, RoomIds: room is null ? null : [room.Id])]);
        DayCheck Check(CentreCalendar? calendar, IReadOnlyList<CheckChild>? who = null) => ScheduleCheck.Check(Monday, SevenToSix, [Bees], who ?? children, [], Ontario, calendar);
        static IEnumerable<int> Hours(DayCheck day) => day.Rooms.Single().Hours.Select(h => h.Children);

        Assert.True(Check(null).Breaks);
        // Nobody comes, so nobody has to be there.
        var closed = Check(Calendar(CalendarKind.Closed));
        Assert.All(Hours(closed), children => Assert.Equal(0, children));
        Assert.False(closed.Breaks);
        Assert.All(Hours(Check(Calendar(CalendarKind.Closed, room: Bees))), children => Assert.Equal(0, children));
        Assert.Equal([0, 0, 0, 6, 6, 6, 6, 0, 0, 0, 0], Hours(Check(Calendar(CalendarKind.Closed, room: Steps))));
        Assert.Equal([0, 0, 0, 6, 6, 0, 0, 0, 0, 0, 0], Hours(Check(Calendar(CalendarKind.ClosesEarly, new(12, 0)))));

        // Without school, those who come before and after it are there in between too.
        var aroundSchool = children.Select(c => c with
        {
            Weeks = [c.Weeks[0] with { Days = [.. c.Weeks[0].Days.Select(d => new ScheduleDay(d.Day, new(7, 0), new(9, 0), new(15, 0), new(17, 0)))] }],
        }).ToList();
        Assert.Equal([6, 6, 0, 0, 0, 0, 0, 0, 6, 6, 0], Hours(Check(Calendar(CalendarKind.Event), aroundSchool)));
        Assert.Equal([6, 6, 6, 6, 6, 6, 6, 6, 6, 6, 0], Hours(Check(Calendar(CalendarKind.NoSchool), aroundSchool)));

        // A child whose family said they're away isn't named for a day nobody comes.
        var away = children[0] with { Away = new HashSet<DateOnly> { Monday, Monday.AddDays(1) } };
        Assert.Equal([Monday.AddDays(1)], away.AwayOn([Monday, Monday.AddDays(1)], Calendar(CalendarKind.Closed)));
    }

    [Fact]
    public void ChildrenNotStartedOrWithoutAWeek_AreNotCounted_AndAWeekendDayIsEmpty()
    {
        var noWeek = new CheckChild("No week", Bees.Id, Monday.AddMonths(-24), null, []);
        var later = Toddler("Starts next week", "08:00", "17:00", Monday.AddDays(7));
        var day = ScheduleCheck.Check(Monday, SevenToSix, [Bees], [noWeek, later], [], Ontario);
        Assert.All(day.Rooms.Single().Hours, h => Assert.Equal((0, 0, false), (h.Children, h.CountingStaff, h.Breaks)));
        Assert.False(day.Breaks);
    }

    [Fact]
    public void TheReducedRatio_AppliesInTheArrivalWindow_AndACookCountsOnlyOnThePremises()
    {
        // Seven toddlers from opening: 1:8 until 8:30 is enough for one educator; at 8:30 it isn't.
        var children = Enumerable.Range(1, 7).Select(i => Toddler($"Toddler {i}", "07:00", "09:00")).ToList();
        CheckShift[] shifts = [Shift("Grace", Bees, "07:00", "15:00"), Shift("Rosa", null, "07:00", "15:00", StaffKind.Other)];
        var hours = ScheduleCheck.Check(Monday, SevenToSix, [Bees], children, shifts, Ontario).Rooms.Single().Hours;
        Assert.False(hours[0].Breaks);
        Assert.Equal("At 8:30 AM: Busy Bees needs 2 staff for 7 children; 1 scheduled.", hours[1].Problem);

        // Alone with the infants, the cook makes the second adult on the premises; no room counts them.
        var infants = Enumerable.Range(1, 4).Select(i => Child($"Infant {i}", Steps, Monday.AddMonths(-8), "09:00", "12:00")).ToList();
        var oneEducator = ScheduleCheck.Check(Monday, SevenToSix, [Steps], infants, [Shift("Amara", Steps, "09:00", "12:00")], Ontario);
        Assert.Equal("At 9:00 AM: The centre needs at least 2 adults on the premises for 4 children; 1 is scheduled.", oneEducator.Premises[2].Problem);
        var withCook = ScheduleCheck.Check(Monday, SevenToSix, [Steps], infants,
            [Shift("Amara", Steps, "09:00", "12:00"), Shift("Rosa", null, "07:00", "15:00", StaffKind.Other)], Ontario);
        Assert.DoesNotContain(withCook.Premises, h => h.Breaks);
        // Four infants need two staff in the room at 3:10, whoever else is on the premises.
        Assert.Equal("At 9:00 AM: Tiny Steps needs 2 staff for 4 children; 1 scheduled.", withCook.Rooms.Single().Hours[2].Problem);
    }

    [Fact]
    public void TheHoursChecked_FollowTheOpeningHours()
    {
        Assert.Equal([(new TimeOnly(7, 30), new TimeOnly(8, 30)), (new TimeOnly(8, 30), new TimeOnly(9, 0))],
            ScheduleCheck.Windows(new TimeOnly(7, 30), new TimeOnly(9, 0)));
        var (opens, closes) = ScheduleCheck.Hours(new ProgramDay(null, null, IsOpen24Hours: true));
        Assert.Equal(24, ScheduleCheck.Windows(opens, closes).Count);
        Assert.Equal((new TimeOnly(7, 0), new TimeOnly(18, 0)), ScheduleCheck.Hours(new ProgramDay(null, null)));
    }

    // ---- Alberta (Alberta plan, task 4) ----

    private static readonly GuardRules Alberta = GuardRuleBook.ToGuardRules(AlbertaRules.Pack2021, AlbertaRules.Ratios2021);

    private static readonly CheckRoom Poplar = new(Guid.NewGuid(), "Poplar", AgeGroup.DayCare19MonthsTo2Years, 12, new RestPeriod(new TimeOnly(12, 30), 120));

    private static List<CheckChild> Twos(int count) =>
        Enumerable.Range(1, count).Select(i => Child($"Child {i}", Poplar, Monday.AddMonths(-28), "07:00", "16:00")).ToList();

    [Fact]
    public void InAlberta_TheRestPeriodLowersTheRatio_AndArrivalDoesNot()
    {
        // 1:6 awake and 1:12 at rest: the second educator may be away from 12:30 to 2:30, not at 7:00.
        CheckShift[] shifts =
        [
            Shift("Grace", Poplar, "07:00", "16:00"), Shift("Liam", Poplar, "08:00", "12:30"), Shift("Liam", Poplar, "14:30", "16:00"),
            Shift("Rosa", null, "07:00", "16:00", StaffKind.Other),
        ];
        var hours = ScheduleCheck.Check(Monday, SevenToSix, [Poplar], Twos(12), shifts, Alberta).Rooms.Single().Hours;

        Assert.Equal(["7 AM"], hours.Where(h => h.Breaks).Select(h => h.Label));
        Assert.Equal("At 7:00 AM: Poplar needs 2 staff for 12 children; 1 scheduled.", hours[0].Problem);

        var noRest = ScheduleCheck.Check(Monday, SevenToSix, [Poplar with { RestPeriod = null }], Twos(12), shifts, Alberta).Rooms.Single().Hours;
        Assert.Equal(["7 AM", "12 PM", "1 PM", "2 PM"], noRest.Where(h => h.Breaks).Select(h => h.Label));
        Assert.Equal("At 12:30 PM: Poplar needs 2 staff for 12 children; 1 scheduled.", noRest[5].Problem);
    }

    [Fact]
    public void InAlberta_ABreakAtRest_SaysScheduled_InBothLanguages()
    {
        CheckShift[] shifts = [Shift("Grace", Poplar, "07:00", "16:00"), Shift("Liam", Poplar, "07:00", "12:30"), Shift("Amara", Poplar, "07:00", "12:30")];

        Assert.Equal("At 12:30 PM: Poplar needs 2 staff for 13 children, even at the rest ratio of 1:12; 1 scheduled.", AtRest());
        Assert.Equal("À 12 h 30 : Poplar a besoin de 2 membres du personnel pour 13 enfants, même au ratio de repos de 1:12; prévus à l'horaire : 1.",
            Languages.In(Languages.French, AtRest));

        // Thirteen is over the largest group all day, so only the rest period's hours are looked at.
        string? AtRest() => ScheduleCheck.Check(Monday, new ProgramDay(new TimeOnly(12, 30), new TimeOnly(14, 30)), [Poplar], Twos(13), shifts, Alberta)
            .Rooms.Single().Hours[0].Problem;
    }

    [Fact]
    public void InAlberta_TheTwoAdults_AreStaff_ACookToo_ButNotAVolunteerOrAParent()
    {
        var fives = new CheckRoom(Guid.NewGuid(), "Spruce", AgeGroup.DayCare4YearsAndOlder, 20, null);
        var seven = Enumerable.Range(1, 7).Select(i => Child($"Child {i}", fives, Monday.AddMonths(-55), "09:00", "10:00")).ToList();
        HourCheck NineToTen(CheckRoom room, IReadOnlyList<CheckChild> children, StaffKind second) => ScheduleCheck.Check(
            Monday, new ProgramDay(new TimeOnly(9, 0), new TimeOnly(10, 0)), [room], children,
            [Shift("Grace", room, "09:00", "10:00"), Shift("Second", second == StaffKind.Other ? null : room, "09:00", "10:00", second)], Alberta).Premises.Single();

        foreach (var second in new[] { StaffKind.StudentOrVolunteer, StaffKind.DutyParent, StaffKind.ResourceConsultant })
        {
            var hour = NineToTen(fives, seven, second);
            Assert.Equal((7, 1, 2), (hour.Children, hour.CountingStaff, hour.StaffRequired));
            Assert.Equal("At 9:00 AM: The centre needs at least 2 adult staff members on duty for 7 children; 1 is scheduled.", hour.Problem);
        }
        Assert.All([StaffKind.Employee, StaffKind.Supervisor, StaffKind.StudentEmployee, StaffKind.Other], second => Assert.False(NineToTen(fives, seven, second).Breaks));

        // A parent helps out in preschool care: there they are one of the two.
        var foxes = new CheckRoom(Guid.NewGuid(), "Foxes", AgeGroup.PreschoolCare3YearsAndOlder, 24, null);
        var preschoolers = seven.Select(c => c with { RoomId = foxes.Id }).ToList();
        Assert.False(NineToTen(foxes, preschoolers, StaffKind.DutyParent).Breaks);
        Assert.True(NineToTen(foxes, preschoolers, StaffKind.StudentOrVolunteer).Breaks);
    }

    [Fact]
    public void InAlberta_TheSupervisorCounts_WhileDaycareNeedsFewerThanSevenStaff_WhateverTheOutOfSchoolRooms()
    {
        var spruce = new CheckRoom(Guid.NewGuid(), "Spruce", AgeGroup.DayCare4YearsAndOlder, 40, null); // 4 staff, with Poplar 6
        var afterSchool = new CheckRoom(Guid.NewGuid(), "After school", AgeGroup.OutOfSchoolCare, 30, null); // 2 staff
        CheckShift[] shifts = [Shift("Sam", Poplar, "07:00", "16:00", StaffKind.Supervisor), Shift("Grace", Poplar, "07:00", "16:00")];

        Assert.DoesNotContain(Hours(Poplar, spruce, afterSchool), h => h.Breaks);
        // One more daycare room and it needs seven.
        var birch = new CheckRoom(Guid.NewGuid(), "Birch", AgeGroup.DayCare3Years, 8, null);
        Assert.Equal("At 7:00 AM: Poplar needs 2 staff for 12 children; 1 scheduled.", Hours(Poplar, spruce, afterSchool, birch)[0].Problem);

        IReadOnlyList<HourCheck> Hours(params CheckRoom[] rooms) =>
            ScheduleCheck.Check(Monday, SevenToSix, rooms, Twos(12), shifts, Alberta).Rooms[0].Hours;
    }

    // ---- Who must be on duty, in Alberta (Alberta plan, task 7) ----

    private static CheckShift Duty(string name, CheckRoom? room, string starts, string ends, StaffKind kind = StaffKind.Employee,
        bool level2 = false, bool firstAid = false, bool supervises = false, bool adult = true) =>
        Shift(name, room, starts, ends, kind) with { IsQualified = level2, HasFirstAid = firstAid, Supervises = supervises, IsAdult = adult };

    [Fact]
    public void InAlberta_ADayChecksWhoIsOnDuty_HourByHour()
    {
        // Twelve twos from 7:00 to 16:00. Priya supervises and has first aid, but comes at 9:00;
        // Liam takes her place from 8:00. Grace, the only one at Level 2 in the room, leaves at 15:00.
        CheckShift[] shifts =
        [
            Duty("Grace", Poplar, "07:00", "15:00", level2: true),
            Duty("Liam", Poplar, "08:00", "16:00", supervises: true),
            Duty("Kai", Poplar, "07:00", "16:00"),
            Duty("Priya", null, "09:00", "16:00", StaffKind.Supervisor, level2: true, firstAid: true, supervises: true),
        ];

        var day = ScheduleCheck.Check(Monday, SevenToSix, [Poplar], Twos(12), shifts, Alberta);

        Assert.Equal(["Daycare: Level 2 or higher", "Supervisor, or someone in their place", "First aid"], day.Staffing.Select(s => s.Name));
        // From 7:00: "-" is an hour the rule doesn't apply to: Daycare's share runs from 8:30 to 4:30,
        // and the children leave at 16:00. In the 8 AM hour it is 1 of 3 from 8:30.
        Assert.Equal("- 1/1 1/1 1/1 1/1 1/1 1/1 1/1 0/1! - -", Hours(day.Staffing[0]));
        Assert.Equal("0/1! 1/1 2/1 2/1 2/1 2/1 2/1 2/1 2/1 - -", Hours(day.Staffing[1]));
        Assert.Equal("0/1! 0/1! 1/1 1/1 1/1 1/1 1/1 1/1 1/1 - -", Hours(day.Staffing[2]));

        // Hours in a row with the same problem are one stretch.
        Assert.Equal(
            [
                (new TimeOnly(7, 0), new TimeOnly(8, 0), "Neither the program supervisor nor anyone designated to take their place is on duty. Alta. Reg. 143/2008, Schedule 1, s. 26(1) to (4)."),
                (new TimeOnly(7, 0), new TimeOnly(9, 0), "No staff member with a valid first aid certificate on file is on duty. Alta. Reg. 143/2008, Schedule 1, s. 25(3)."),
                (new TimeOnly(15, 0), new TimeOnly(16, 0), "Daycare has 0 of its 2 staff on duty at Level 2 or higher, and needs 1 (one in 3, from 8:30 AM to 4:30 PM). Alta. Reg. 143/2008, Schedule 1, s. 30(a)."),
            ],
            day.StaffingGaps.Select(g => (g.From, g.To, g.Problem)));
        Assert.True(day.Breaks);

        // With no children expected nobody has to be there.
        var empty = ScheduleCheck.Check(Monday, SevenToSix, [Poplar], [], shifts, Alberta);
        Assert.All(empty.Staffing, s => Assert.All(s.Hours, Assert.Null));
        Assert.Empty(empty.StaffingGaps);
        // And Ontario's schedule has no such rows.
        Assert.Empty(ScheduleCheck.Check(Monday, SevenToSix, [Bees], [Toddler("Maya", "08:00", "16:00")], [Shift("Grace", Bees, "08:00", "16:00")], Ontario).Staffing);

        static string Hours(StaffingDayCheck check) => string.Join(' ', check.Hours.Select(h => h is null ? "-" : $"{h.Have}/{h.Needed}{(h.Breaks ? "!" : "")}"));
    }

    [Fact]
    public void InAlberta_ThePeopleWhoCountTowardTheRatio_AreTheOnesInTheShare()
    {
        // A preschool-care room and an out-of-school room, each with its own share, one in four.
        var foxes = new CheckRoom(Guid.NewGuid(), "Foxes", AgeGroup.PreschoolCare3YearsAndOlder, 24, null);
        var afterSchool = new CheckRoom(Guid.NewGuid(), "After school", AgeGroup.OutOfSchoolCare, 30, null);
        CheckChild[] children = [Child("Fox", foxes, Monday.AddMonths(-40), "09:00", "12:00"), Child("Big", afterSchool, Monday.AddMonths(-90), "15:00", "17:00")];
        CheckShift[] shifts =
        [
            Duty("Grace", foxes, "09:00", "12:00"),
            Duty("Pat", foxes, "09:00", "12:00", StaffKind.DutyParent),
            Duty("Vera", foxes, "09:00", "12:00", StaffKind.StudentOrVolunteer, level2: true),
            Duty("Priya", afterSchool, "15:00", "17:00", StaffKind.Supervisor, level2: true, supervises: true),
        ];

        var day = ScheduleCheck.Check(Monday, new ProgramDay(new TimeOnly(9, 0), new TimeOnly(17, 0)), [foxes, afterSchool], children, shifts, Alberta);

        Assert.Equal(["Out-of-school care: Level 2 or higher", "Preschool care: Level 2 or higher", "Supervisor, or someone in their place", "First aid"], day.Staffing.Select(s => s.Name));
        // The volunteer's level doesn't help, and the parent isn't one of the staff.
        Assert.Equal((0, 1), day.Staffing[1].Hours[0] is { } nine ? (nine.Have, nine.Needed) : default);
        // The supervisor counts toward the out-of-school ratio, so is one of its staff.
        Assert.Equal((1, 1), day.Staffing[0].Hours[6] is { } three ? (three.Have, three.Needed) : default);
        // Only the preschool-care child is there in the morning: no supervisor has to be.
        Assert.Null(day.Staffing[2].Hours[0]);
        Assert.False(day.Staffing[2].Hours[6]!.Breaks);
    }

    [Fact]
    public void InAlberta_SomeoneUnder18_AddsARow_AndIsntOneOfTheTwoAdults()
    {
        CheckShift[] shifts =
        [
            Duty("Grace", Poplar, "07:00", "16:00", level2: true, firstAid: true, supervises: true),
            Duty("Kai", Poplar, "07:00", "16:00", adult: false),
            Duty("Noor", Poplar, "07:00", "08:00", adult: false),
        ];

        var day = ScheduleCheck.Check(Monday, SevenToSix, [Poplar], Twos(7), shifts, Alberta);

        var row = day.Staffing.Single(s => s.Name == "An adult at Level 2 or higher for each person under 18");
        Assert.Equal(["1/2", "1/1"], row.Hours.Take(2).Select(h => $"{h!.Have}/{h.Needed}"));
        Assert.Equal((7, 1, 2, true), day.Premises[1] is { } hour ? (hour.Children, hour.CountingStaff, hour.StaffRequired, hour.Breaks) : default);
        // The ratio itself is met: a primary staff member is 16 or older (s. 1).
        Assert.DoesNotContain(day.Rooms.Single().Hours, h => h.Breaks);
    }

    [Fact]
    public void InAlberta_WhoIsMissing_ReadsInFrench()
    {
        var (names, gaps) = Languages.In(Languages.French, () =>
        {
            var day = ScheduleCheck.Check(Monday, SevenToSix, [Poplar], Twos(3), [Duty("Kai", Poplar, "07:00", "16:00", level2: true, adult: false)], Alberta);
            return (day.Staffing.Select(s => s.Name).ToList(), day.StaffingGaps.Select(g => g.Problem).ToList());
        });

        Assert.Equal(["Garderie : niveau 2 ou plus", "Personne superviseure, ou quelqu'un qui la remplace", "Secourisme", "Un adulte de niveau 2 ou plus pour chaque personne de moins de 18 ans"], names);
        Assert.Equal(
            [
                "Ni la personne superviseure du programme ni quelqu'un désigné pour la remplacer n'est en service. Alta. Reg. 143/2008, Schedule 1, s. 26(1) to (4).",
                "Aucun membre du personnel ayant un certificat de secourisme valide au dossier n'est en service. Alta. Reg. 143/2008, Schedule 1, s. 25(3).",
                "Une personne de moins de 18 ans est en service, sans adulte de niveau 2 ou plus pour la superviser. Alta. Reg. 143/2008, Schedule 1, s. 25(1.1) and (1.2).",
            ],
            gaps);
    }

    // ---- In French (Milestone 4.4, task 5c) ----

    [Fact]
    public void TheCheck_ReadsInFrench_WithScheduledInPlaceOfHere()
    {
        var children = Enumerable.Range(1, 6).Select(i => Toddler($"Toddler {i}", "10:00", "14:00")).ToList();
        CheckShift[] shifts = [Shift("Grace", Bees, "07:00", "15:00"), Shift("Liam", Bees, "11:00", "17:00")];

        var (labels, room, premises) = Languages.In(Languages.French, () =>
        {
            var day = ScheduleCheck.Check(Monday, SevenToSix, [Bees], children, shifts, Ontario);
            return (day.Rooms.Single().Hours.Select(h => h.Label).ToList(), day.Rooms.Single().Hours[3].Problem, day.Premises[3].Problem);
        });
        Assert.Equal(["7 h", "8 h", "9 h", "10 h", "11 h", "12 h", "13 h", "14 h", "15 h", "16 h", "17 h"], labels);
        Assert.Equal("À 10 h 00 : Busy Bees a besoin de 2 membres du personnel pour 6 enfants; prévus à l'horaire : 1.", room);
        Assert.Equal("À 10 h 00 : Le centre doit avoir au moins 2 adultes sur les lieux pour 6 enfants; 1 est prévu à l'horaire.", premises);
    }
}
