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
        Assert.Equal(["7 h", "8 h", "9 h", "10 h", "11 h", "12 h", "13 h", "14 h", "15 h", "16 h", "17 h"], labels);
        Assert.Equal("À 10 h 00 : Busy Bees a besoin de 2 membres du personnel pour 6 enfants; prévus à l'horaire : 1.", room);
        Assert.Equal("À 10 h 00 : Le centre doit avoir au moins 2 adultes sur les lieux pour 6 enfants; 1 est prévu à l'horaire.", premises);
    }
}
