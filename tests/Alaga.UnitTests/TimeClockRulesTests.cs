using Alaga.Data.Entities;
using Alaga.Web.Schedule;

namespace Alaga.UnitTests;

/// <summary>Milestone 3.4, task 4: where a staff member stands on the time clock, and what can come next.</summary>
public class TimeClockRulesTests
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    // 7:02 AM in Toronto on Monday, December 7, 2026 (EST, UTC-5).
    private static readonly DateTimeOffset SevenOhTwo = new(2026, 12, 7, 12, 2, 0, TimeSpan.Zero);

    private static PunchRow Punch(TimePunchKind kind, int minutesLater) => new(Guid.NewGuid(), Guid.Empty, kind, SevenOhTwo.AddMinutes(minutesLater));

    [Fact]
    public void TheLatestPunch_SaysWhereTheyStand_AndWhatCanComeNext()
    {
        Assert.Equal(new ClockStatus(ClockState.Out, null), TimeClockRules.StatusOf([]));
        PunchRow[] day = [Punch(TimePunchKind.ClockIn, 0), Punch(TimePunchKind.BreakStart, 180), Punch(TimePunchKind.BreakEnd, 210)];
        Assert.Equal(new ClockStatus(ClockState.In, SevenOhTwo), TimeClockRules.StatusOf(day[..1]));
        Assert.Equal(new ClockStatus(ClockState.OnBreak, SevenOhTwo.AddMinutes(180)), TimeClockRules.StatusOf(day[..2]));
        // In any order: the latest by time counts.
        Assert.Equal(new ClockStatus(ClockState.In, SevenOhTwo.AddMinutes(210)), TimeClockRules.StatusOf(day.Reverse()));
        Assert.Equal(ClockState.Out, TimeClockRules.StatusOf([.. day, Punch(TimePunchKind.ClockOut, 480)]).State);

        Assert.Equal([TimePunchKind.ClockIn], TimeClockRules.Next(ClockState.Out));
        Assert.Equal([TimePunchKind.BreakStart, TimePunchKind.ClockOut], TimeClockRules.Next(ClockState.In));
        Assert.Equal([TimePunchKind.BreakEnd], TimeClockRules.Next(ClockState.OnBreak));
        Assert.Null(TimeClockRules.Refusal(ClockState.In, TimePunchKind.ClockOut));
        Assert.Equal("You're already clocked in.", TimeClockRules.Refusal(ClockState.In, TimePunchKind.ClockIn));
        Assert.Equal("You're not on a break.", TimeClockRules.Refusal(ClockState.In, TimePunchKind.BreakEnd));
        Assert.Equal("You're not clocked in.", TimeClockRules.Refusal(ClockState.Out, TimePunchKind.ClockOut));
        Assert.Equal("You're on a break: end it first.", TimeClockRules.Refusal(ClockState.OnBreak, TimePunchKind.ClockOut));
    }

    [Fact]
    public void Times_ReadAtTheCentre_WithTheDayWhenItIsntToday()
    {
        var monday = new DateOnly(2026, 12, 7);
        Assert.Equal("7:02 AM", TimeClockRules.At(SevenOhTwo, Toronto, monday));
        Assert.Equal("December 7 at 7:02 AM", TimeClockRules.At(SevenOhTwo, Toronto, monday.AddDays(1)));
        Assert.Equal("Clocked in since 7:02 AM", TimeClockRules.StatusText(new ClockStatus(ClockState.In, SevenOhTwo), Toronto, monday));
        Assert.Equal("On a break since 10:02 AM", TimeClockRules.StatusText(new ClockStatus(ClockState.OnBreak, SevenOhTwo.AddHours(3)), Toronto, monday));
        Assert.Equal("Clocked out", TimeClockRules.StatusText(new ClockStatus(ClockState.Out, null), Toronto, monday));
    }
}
