using Alaga.Data.Entities;
using Alaga.Web.Schedule;

namespace Alaga.UnitTests;

/// <summary>Milestone 3.4, task 5: what a time off request needs, and how it reads.</summary>
public class TimeOffRulesTests
{
    // Monday, December 7, 2026.
    private static readonly DateOnly Today = new(2026, 12, 7);

    private static TimeOffRow Row(DateOnly first, DateOnly last, TimeOffState state = TimeOffState.Requested) =>
        new(Guid.NewGuid(), Guid.Empty, "Grace Mensah", first, last, null, state, DateTimeOffset.UnixEpoch, null);

    [Fact]
    public void TheDays_ReadAsOneDayOrFromAndTo()
    {
        Assert.Equal("Monday, December 14", TimeOffRules.Days(Today.AddDays(7), Today.AddDays(7)));
        Assert.Equal("Monday, December 14 to Friday, December 18", TimeOffRules.Days(Today.AddDays(7), Today.AddDays(11)));
        Assert.Equal("Monday, December 14 to Friday, December 18", Row(Today.AddDays(7), Today.AddDays(11)).Days);
        Assert.Equal("Waiting for a decision", TimeOffRules.StateText(TimeOffState.Requested));
        Assert.Equal("Approved", TimeOffRules.StateText(TimeOffState.Approved));
        Assert.Equal("Declined", TimeOffRules.StateText(TimeOffState.Declined));
        var week = Row(Today.AddDays(7), Today.AddDays(11));
        Assert.True(week.Covers(Today.AddDays(7)) && week.Covers(Today.AddDays(11)));
        Assert.False(week.Covers(Today.AddDays(6)) || week.Covers(Today.AddDays(12)));
    }

    [Fact]
    public void ARequest_NeedsBothDays_FromToday_InOrder_NotOverlappingAnother_AndAShortNote()
    {
        Assert.Empty(TimeOffRules.Check(new(Today, Today, null), [], Today));
        Assert.Empty(TimeOffRules.Check(new(Today.AddDays(7), Today.AddDays(11), "Family wedding"), [], Today));
        Assert.Equal(["Choose the first day off.", "Choose the last day off."], TimeOffRules.Check(new(null, null, null), [], Today));
        Assert.Equal(["That day has passed: ask from today on."], TimeOffRules.Check(new(Today.AddDays(-1), Today, null), [], Today));
        Assert.Equal(["The last day can't be before the first."], TimeOffRules.Check(new(Today.AddDays(3), Today.AddDays(2), null), [], Today));
        // Overlapping a request that stands, at either end.
        var asked = Row(Today.AddDays(7), Today.AddDays(11));
        Assert.Equal(["You've already asked for Monday, December 14 to Friday, December 18."],
            TimeOffRules.Check(new(Today.AddDays(4), Today.AddDays(7), null), [asked], Today));
        Assert.Equal(["You've already asked for Monday, December 14 to Friday, December 18."],
            TimeOffRules.Check(new(Today.AddDays(11), Today.AddDays(14), null), [asked], Today));
        // The days either side are fine.
        Assert.Empty(TimeOffRules.Check(new(Today.AddDays(4), Today.AddDays(6), null), [asked], Today));
        Assert.Empty(TimeOffRules.Check(new(Today.AddDays(12), Today.AddDays(12), null), [asked], Today));
        Assert.Equal(["Keep the note to 500 characters."], TimeOffRules.Check(new(Today, Today, new string('x', 501)), [], Today));
        Assert.Empty(TimeOffRules.Check(new(Today, Today, new string('x', 500)), [], Today));
    }
}
