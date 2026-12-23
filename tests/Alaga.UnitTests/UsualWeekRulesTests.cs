using Alaga.Ratios;
using Alaga.Web.Children;

namespace Alaga.UnitTests;

/// <summary>Milestone 3.4, task 1: a child's usual week: what a week to record needs, how it reads, and which applies.</summary>
public class UsualWeekRulesTests
{
    private static readonly TimeOnly Seven = new(7, 0);

    private static readonly TimeOnly Eight = new(8, 0);

    private static readonly TimeOnly Noon = new(12, 0);

    private static readonly TimeOnly HalfPastFour = new(16, 30);

    private static readonly TimeOnly Six = new(18, 0);

    private static Dictionary<DayOfWeek, DayInput> Form(params (DayOfWeek Day, TimeOnly? Arrives, TimeOnly? Leaves)[] days) =>
        UsualWeekRules.Week.ToDictionary(d => d, d => days.Any(x => x.Day == d)
            ? new DayInput(true, days.First(x => x.Day == d).Arrives, days.First(x => x.Day == d).Leaves)
            : new DayInput(false, null, null));

    private static UsualWeekRow Row(DateOnly startsOn, int recordedMinutes, params ScheduleDay[] days) =>
        new(Guid.NewGuid(), startsOn, days, new DateTimeOffset(2026, 12, 1, 12, recordedMinutes, 0, TimeSpan.Zero), "Dana Director");

    [Fact]
    public void AWeekToRecord_NeedsItsFirstDay_ADay_AndTimesWithinTheOpeningHours()
    {
        Assert.Equal(["Enter the first day this week applies.", "Tick at least one day the child comes."],
            UsualWeekRules.Check(null, Form(), Seven, Six));
        Assert.Equal([
            "Enter the times for Monday.",
            "On Tuesday, the child must arrive before they leave.",
            "On Wednesday, the times must be within the centre's opening hours, 7:00 AM to 6:00 PM.",
        ], UsualWeekRules.Check(new DateOnly(2026, 12, 7), Form(
            (DayOfWeek.Monday, Eight, null),
            (DayOfWeek.Tuesday, Noon, Eight),
            (DayOfWeek.Wednesday, new TimeOnly(6, 45), HalfPastFour),
            (DayOfWeek.Thursday, Eight, HalfPastFour)), Seven, Six));
        // A day left unticked needs no times; a centre without hours (or open all day) takes any times.
        Assert.Empty(UsualWeekRules.Check(new DateOnly(2026, 12, 7), Form((DayOfWeek.Saturday, new TimeOnly(6, 0), new TimeOnly(23, 0))), null, null));
        Assert.Equal([new ScheduleDay(DayOfWeek.Thursday, Eight, HalfPastFour)],
            UsualWeekRules.DaysOf(Form((DayOfWeek.Thursday, Eight, HalfPastFour))));
    }

    [Fact]
    public void ASecondVisitInADay_NeedsBothItsTimes_AfterTheFirst_WithinTheOpeningHours()
    {
        // Alberta plan, task 19: before school and after it.
        var (school, after) = (new TimeOnly(8, 30), new TimeOnly(15, 15));
        IReadOnlyList<string> Check(TimeOnly? returns, TimeOnly? leavesAgain) => UsualWeekRules.Check(new DateOnly(2026, 12, 7),
            new Dictionary<DayOfWeek, DayInput> { [DayOfWeek.Monday] = new(true, Seven, school, returns, leavesAgain) }, Seven, Six);

        Assert.Empty(Check(after, new(17, 30)));
        Assert.Empty(Check(null, null));
        Assert.Equal(["On Monday, enter both times of the second visit, or neither."], Check(after, null));
        Assert.Equal(["On Monday, enter both times of the second visit, or neither."], Check(null, new(17, 30)));
        const string Order = "On Monday, the second visit must start after the first one ends, and end after it starts.";
        Assert.Equal([Order], Check(school, new(17, 30)));
        Assert.Equal([Order], Check(after, after));
        Assert.Equal(["On Monday, the times must be within the centre's opening hours, 7:00 AM to 6:00 PM."], Check(after, new(18, 15)));
    }

    [Fact]
    public void ADayWithTwoVisits_ReadsWithBoth_AndTheChildIsNotExpectedBetweenThem()
    {
        ScheduleDay Twice(DayOfWeek day) => new(day, Seven, new(8, 30), new(15, 15), new(17, 30));
        var week = Row(new DateOnly(2026, 9, 1), 0, [Twice(DayOfWeek.Monday), Twice(DayOfWeek.Tuesday), Twice(DayOfWeek.Wednesday), new(DayOfWeek.Friday, Eight, Noon)]);
        Assert.Equal("Monday to Wednesday, 7:00 AM to 8:30 AM and 3:15 PM to 5:30 PM; Friday, 8:00 AM to 12:00 PM", UsualWeekRules.Describe(week.Days));
        Assert.Equal([(Seven, new TimeOnly(8, 30)), (new TimeOnly(15, 15), new TimeOnly(17, 30))], week.Days[0].Visits);
        Assert.Equal([(Eight, Noon)], week.Days[^1].Visits);

        var monday = new DateOnly(2026, 12, 7);
        Assert.Equal([false, true, false, false, true, true, false],
            new TimeOnly[] { new(6, 59), new(8, 29), new(8, 30), new(15, 14), new(15, 15), new(17, 29), new(17, 30) }.Select(at => UsualWeekRules.ExpectedAt(week.On(monday.DayOfWeek), at)));

        // What the form holds is what is recorded, and the stored week reads back the same.
        var input = new Dictionary<DayOfWeek, DayInput> { [DayOfWeek.Monday] = new(true, Seven, new(8, 30), new(15, 15), new(17, 30)) };
        Assert.Equal([Twice(DayOfWeek.Monday)], UsualWeekRules.DaysOf(input));
        var stored = new Alaga.Data.Entities.ChildSchedule { RecordedByName = "Dana Director" };
        foreach (var day in UsualWeekRules.Week)
        {
            stored.Set(day, (Seven, new(8, 30)));
            stored.SetSecondVisit(day, day == DayOfWeek.Sunday ? null : (new(15, 15), new(17, 30)));
        }
        Assert.Equal([.. UsualWeekRules.Week.Take(6).Select(Twice), new ScheduleDay(DayOfWeek.Sunday, Seven, new(8, 30))], ChildScheduleService.RowOf(stored).Days);
    }

    [Fact]
    public void AWeek_ReadsWithItsDaysTogether()
    {
        ScheduleDay Day(DayOfWeek day, TimeOnly arrives, TimeOnly leaves) => new(day, arrives, leaves);
        Assert.Equal("Monday to Friday, 8:00 AM to 4:30 PM", UsualWeekRules.Describe(
            [Day(DayOfWeek.Monday, Eight, HalfPastFour), Day(DayOfWeek.Tuesday, Eight, HalfPastFour), Day(DayOfWeek.Wednesday, Eight, HalfPastFour),
             Day(DayOfWeek.Thursday, Eight, HalfPastFour), Day(DayOfWeek.Friday, Eight, HalfPastFour)]));
        Assert.Equal("Monday, Wednesday and Friday, 8:00 AM to 12:00 PM; Tuesday, 7:00 AM to 6:00 PM", UsualWeekRules.Describe(
            [Day(DayOfWeek.Monday, Eight, Noon), Day(DayOfWeek.Tuesday, Seven, Six), Day(DayOfWeek.Wednesday, Eight, Noon), Day(DayOfWeek.Friday, Eight, Noon)]));
        Assert.Equal("Saturday and Sunday, 8:00 AM to 12:00 PM", UsualWeekRules.Describe([Day(DayOfWeek.Saturday, Eight, Noon), Day(DayOfWeek.Sunday, Eight, Noon)]));
        Assert.Equal("No days", UsualWeekRules.Describe([]));
    }

    [Fact]
    public void TheWeekThatApplies_IsTheLatestStartedOnOrBeforeTheDay_TheLastRecordedFirst()
    {
        var full = Row(new DateOnly(2026, 9, 1), 0, new ScheduleDay(DayOfWeek.Monday, Eight, HalfPastFour));
        var corrected = Row(new DateOnly(2026, 9, 1), 5, new ScheduleDay(DayOfWeek.Monday, Eight, Noon));
        var later = Row(new DateOnly(2027, 1, 4), 1, new ScheduleDay(DayOfWeek.Tuesday, Eight, Noon));
        UsualWeekRow[] weeks = [full, later, corrected];

        Assert.Null(UsualWeekRules.InForce(weeks, new DateOnly(2026, 8, 31)));
        Assert.Same(corrected, UsualWeekRules.InForce(weeks, new DateOnly(2026, 12, 7)));
        Assert.Same(later, UsualWeekRules.Next(weeks, new DateOnly(2026, 12, 7)));
        Assert.Same(later, UsualWeekRules.InForce(weeks, new DateOnly(2027, 1, 4)));
        Assert.Null(UsualWeekRules.Next(weeks, new DateOnly(2027, 1, 4)));

        // Expected from arriving until leaving, on its days only. December 7, 2026 is a Monday.
        var monday = new DateOnly(2026, 12, 7);
        Assert.True(ExpectedAt(monday, Eight));
        Assert.True(ExpectedAt(monday, new TimeOnly(16, 29)));
        Assert.False(ExpectedAt(monday, HalfPastFour));
        Assert.False(ExpectedAt(monday, Seven));
        Assert.False(ExpectedAt(monday.AddDays(1), Noon));

        bool ExpectedAt(DateOnly day, TimeOnly at) => UsualWeekRules.ExpectedAt(UsualWeekRules.On(full, day, CentreCalendar.Empty, null), at);
    }

    [Fact]
    public void EveryDemoChild_HasAUsualWeek_WithinTheDemoCentresHours()
    {
        var weeks = Alaga.Data.Demo.DemoData.UsualWeeks;
        Assert.Equal(Alaga.Data.Demo.DemoData.Children.Select(c => c.Id).Order(), weeks.Select(w => w.Child.Id).Order());
        Assert.Equal(weeks.Count, weeks.Select(w => w.Id).Distinct().Count());
        Assert.All(weeks, w => Assert.Empty(UsualWeekRules.Check(new DateOnly(2026, 6, 1),
            UsualWeekRules.Week.ToDictionary(d => d, d => w.Days.Contains(d) ? new DayInput(true, w.Arrives, w.Leaves) : new DayInput(false, null, null)),
            Alaga.Data.Demo.DemoData.OpensAt, Alaga.Data.Demo.DemoData.ClosesAt)));
    }
}
