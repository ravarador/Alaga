using Alaga.Shared;

namespace Alaga.UnitTests;

public class DisplayTimeTests
{
    [Fact]
    public void Format_UsesEasternStandardTimeInWinter()
    {
        var utc = new DateTimeOffset(2026, 11, 3, 19, 4, 0, TimeSpan.Zero);
        Assert.Equal("November 3, 2026 at 2:04 PM EST", DisplayTime.Format(utc, DisplayTime.DefaultTimeZone));
    }

    [Fact]
    public void Format_UsesEasternDaylightTimeInSummer()
    {
        var utc = new DateTimeOffset(2026, 7, 1, 11, 30, 0, TimeSpan.Zero);
        Assert.Equal("July 1, 2026 at 7:30 AM EDT", DisplayTime.Format(utc, DisplayTime.DefaultTimeZone));
    }

    [Fact]
    public void Format_CanShowUtc()
    {
        var utc = new DateTimeOffset(2026, 11, 3, 19, 4, 0, TimeSpan.Zero);
        Assert.Equal("November 3, 2026 at 7:04 PM UTC", DisplayTime.Format(utc, TimeZoneInfo.Utc));
    }
}
