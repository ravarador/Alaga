using Alaga.Data.Platform;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 4.5, task 2: uptime is the share of whole minutes, since measuring began, in which
/// the website recorded that it was up; rounded down, so it never reads better than it was.
/// </summary>
public class UptimeRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 15, 30, 42, TimeSpan.Zero);

    [Fact]
    public void AMinute_IsCutToTheMinute_InUtc()
    {
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 15, 30, 0, TimeSpan.Zero), UptimeRules.Minute(Now));
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 15, 30, 0, TimeSpan.Zero), UptimeRules.Minute(new DateTimeOffset(2026, 12, 7, 10, 30, 59, TimeSpan.FromHours(-5))));
    }

    [Fact]
    public void TheWindow_IsTheWholeMinutesOfThePeriod_SinceMeasuringBegan()
    {
        var thisMinute = UptimeRules.Minute(Now);
        // Measured for a week: the whole last 24 hours, up to the minute still running.
        Assert.Equal((thisMinute.AddHours(-24), thisMinute), UptimeRules.Window(UptimeRules.Day, Now, Now.AddDays(-7)));
        // Measured for 10 minutes: those 10 minutes only, in both periods.
        var first = thisMinute.AddMinutes(-10);
        Assert.Equal((first, thisMinute), UptimeRules.Window(UptimeRules.Day, Now, first.AddSeconds(5)));
        Assert.Equal((first, thisMinute), UptimeRules.Window(UptimeRules.Month, Now, first));
        // Nothing measured yet: no minutes.
        var (from, until) = UptimeRules.Window(UptimeRules.Day, Now, null);
        Assert.Null(UptimeRules.Percent(0, from, until));
    }

    [Theory]
    [InlineData(1440, 1440, 100.0)]
    [InlineData(1439, 1440, 99.93)]
    [InlineData(1438, 1440, 99.86)]
    [InlineData(0, 1440, 0.0)]
    [InlineData(43199, 43200, 99.99)]
    [InlineData(5, 10, 50.0)]
    public void ThePercent_IsRoundedDown(int up, int minutes, double expected)
    {
        var until = UptimeRules.Minute(Now);
        Assert.Equal(expected, UptimeRules.Percent(up, until.AddMinutes(-minutes), until));
    }

    [Fact]
    public void ThePercent_NeverPassesAHundred()
    {
        var until = UptimeRules.Minute(Now);
        Assert.Equal(100.0, UptimeRules.Percent(12, until.AddMinutes(-10), until));
        Assert.Null(UptimeRules.Percent(3, until, until));
    }
}
