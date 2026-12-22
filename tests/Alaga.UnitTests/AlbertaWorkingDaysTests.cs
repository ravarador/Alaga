using System.Globalization;
using Alaga.Web.Safety;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, task 9: Alberta's general holidays, and the two working days in which a written
/// incident report is due (Child care licensing handbook, September 2025, Part 3).
/// </summary>
public class AlbertaWorkingDaysTests
{
    /// <summary>The dates alberta.ca lists for these years ("Alberta general holidays", read Dec 22, 2026).</summary>
    [Theory]
    [InlineData(2026, "01-01 02-16 04-03 05-18 07-01 09-07 10-12 11-11 12-25")]
    [InlineData(2027, "01-01 02-15 03-26 05-24 07-01 09-06 10-11 11-11 12-25")]
    [InlineData(2028, "01-01 02-21 04-14 05-22 07-01 09-04 10-09 11-11 12-25")]
    public void TheGeneralHolidays_AreOnTheDaysTheProvinceLists(int year, string days) =>
        Assert.Equal(days, string.Join(' ', AlbertaWorkingDays.Holidays(year).Keys.Order().Select(d => d.ToString("MM-dd", CultureInfo.InvariantCulture))));

    [Fact]
    public void CanadaDay_IsJuly2_WhenJuly1IsASunday()
    {
        Assert.Equal("Canada Day", AlbertaWorkingDays.Holidays(2029)[new DateOnly(2029, 7, 2)]);
        Assert.False(AlbertaWorkingDays.Holidays(2029).ContainsKey(new DateOnly(2029, 7, 1)));
    }

    [Fact]
    public void AWorkingDay_IsAWeekday_ThatIsNoGeneralHoliday()
    {
        Assert.True(AlbertaWorkingDays.IsWorkingDay(new DateOnly(2026, 12, 9)));
        Assert.False(AlbertaWorkingDays.IsWorkingDay(new DateOnly(2026, 12, 12)));
        Assert.False(AlbertaWorkingDays.IsWorkingDay(new DateOnly(2026, 12, 13)));
        Assert.False(AlbertaWorkingDays.IsWorkingDay(new DateOnly(2026, 12, 25)));
        // The optional holidays count: Easter Monday, Heritage Day, September 30 and Boxing Day (a Monday in 2022).
        Assert.All(
            [new DateOnly(2026, 4, 6), new DateOnly(2026, 8, 3), new DateOnly(2026, 9, 30), new DateOnly(2022, 12, 26)],
            day => Assert.True(AlbertaWorkingDays.IsWorkingDay(day), $"{day:yyyy-MM-dd}"));
    }

    [Theory]
    [InlineData("2026-12-09", "2026-12-11")] // Wednesday: Friday.
    [InlineData("2026-12-11", "2026-12-15")] // Friday: Tuesday.
    [InlineData("2026-12-12", "2026-12-15")] // Saturday: Tuesday.
    [InlineData("2026-12-24", "2026-12-29")] // The Thursday before Christmas: Tuesday.
    [InlineData("2026-12-31", "2027-01-05")] // The Thursday before New Year's Day: Tuesday.
    public void TwoWorkingDays_AreCountedFromTheDayAfter(string from, string to) =>
        Assert.Equal(Day(to), AlbertaWorkingDays.After(Day(from), 2));

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}
