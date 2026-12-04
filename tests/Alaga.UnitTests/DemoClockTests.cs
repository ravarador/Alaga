using Alaga.Web.Demo;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.2, task 8: the demo clock of development and staging sites.</summary>
public class DemoClockTests
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly DateTimeOffset RealNow = new(2026, 12, 4, 22, 0, 0, TimeSpan.Zero); // 5:00 PM in Toronto

    [Fact]
    public void TheClock_ShowsTheRealTime_UntilMoved_ThenTheRealTimeMovedByTheOffset()
    {
        var clock = new DemoClock(new FixedTime(RealNow));
        Assert.Equal(RealNow, clock.GetUtcNow());
        Assert.False(clock.IsMoved);

        clock.MoveBy(TimeSpan.FromHours(-9.75));

        Assert.True(clock.IsMoved);
        Assert.Equal(RealNow.AddHours(-9.75), clock.GetUtcNow());
        Assert.Equal(RealNow, clock.RealUtcNow);

        clock.MoveBy(TimeSpan.Zero);
        Assert.Equal(RealNow, clock.GetUtcNow());
    }

    [Fact]
    public void TheClock_KeepsRunning_FromWhereItWasPut()
    {
        var clock = new DemoClock(TimeProvider.System);
        clock.MoveBy(TimeSpan.FromDays(-1));

        var difference = DateTimeOffset.UtcNow - clock.GetUtcNow();

        Assert.InRange(difference, TimeSpan.FromDays(1) - TimeSpan.FromSeconds(5), TimeSpan.FromDays(1) + TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void TheClock_GoesNoFurtherThanAYearEitherWay()
    {
        var clock = new DemoClock(new FixedTime(RealNow));
        Assert.Null(DemoClock.CheckOffset(TimeSpan.FromDays(366)));
        Assert.Null(DemoClock.CheckOffset(TimeSpan.FromDays(-366)));
        Assert.Equal("Choose a time within 366 days of today.", DemoClock.CheckOffset(TimeSpan.FromDays(367)));

        Assert.Throws<ArgumentOutOfRangeException>(() => clock.MoveBy(TimeSpan.FromDays(-400)));
        Assert.False(clock.IsMoved);
    }

    [Fact]
    public void AnOntarioDateAndTime_BecomesTheRightUtcInstant_InWinterAndSummer()
    {
        Assert.Equal(
            (new DateTimeOffset(2026, 12, 4, 12, 15, 0, TimeSpan.Zero), (string?)null),
            DemoClock.UtcFor(new DateOnly(2026, 12, 4), new TimeOnly(7, 15), Ontario));
        Assert.Equal(
            (new DateTimeOffset(2026, 7, 6, 11, 15, 0, TimeSpan.Zero), (string?)null),
            DemoClock.UtcFor(new DateOnly(2026, 7, 6), new TimeOnly(7, 15), Ontario));
    }

    [Fact]
    public void ATimeSkippedWhenTheClocksGoForward_IsRefused_AndARepeatedOneTakesTheFirst()
    {
        // In 2027 Ontario's clocks go forward at 2:00 on March 14 and back at 2:00 on November 7.
        var (skipped, problem) = DemoClock.UtcFor(new DateOnly(2027, 3, 14), new TimeOnly(2, 30), Ontario);
        Assert.Null(skipped);
        Assert.Equal("2:30 AM doesn't happen on March 14: the clocks go forward then. Choose another time.", problem);

        var (repeated, _) = DemoClock.UtcFor(new DateOnly(2027, 11, 7), new TimeOnly(1, 30), Ontario);
        Assert.Equal(new DateTimeOffset(2027, 11, 7, 5, 30, 0, TimeSpan.Zero), repeated);
    }

    [Theory]
    [InlineData(0, "at the real time")]
    [InlineData(20, "at the real time")]
    [InlineData(-(9 * 60 + 45) * 60, "9 hours 45 minutes behind the real time")]
    [InlineData(60, "1 minute ahead of the real time")]
    [InlineData((24 * 60 + 60 + 2) * 60, "1 day 1 hour 2 minutes ahead of the real time")]
    [InlineData(-2 * 24 * 60 * 60, "2 days behind the real time")]
    public void TheOffset_IsDescribedInWords(int seconds, string expected)
    {
        Assert.Equal(expected, DemoClock.DescribeOffset(TimeSpan.FromSeconds(seconds)));
    }
}
