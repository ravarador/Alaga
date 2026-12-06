using Alaga.Web.Safety;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 3.5, task 2: Ontario's holidays (Legislation Act, 2006, s. 88) and the 10 business
/// days a serious occurrence's summary stays posted (O. Reg. 137/15, s. 38(1)(c)).
/// </summary>
public class OntarioBusinessDaysTests
{
    [Fact]
    public void TheHolidays_Of2026_AreTheTwelveDaysOfSection88()
    {
        Assert.Equal(
            [
                (new DateOnly(2026, 1, 1), "New Year's Day"),
                (new DateOnly(2026, 2, 16), "Family Day"),
                (new DateOnly(2026, 4, 3), "Good Friday"),
                (new DateOnly(2026, 4, 6), "Easter Monday"),
                (new DateOnly(2026, 5, 18), "Victoria Day"),
                (new DateOnly(2026, 7, 1), "Canada Day"),
                (new DateOnly(2026, 9, 7), "Labour Day"),
                (new DateOnly(2026, 10, 12), "Thanksgiving Day"),
                (new DateOnly(2026, 11, 11), "Remembrance Day"),
                (new DateOnly(2026, 12, 25), "Christmas Day"),
                (new DateOnly(2026, 12, 26), "Boxing Day"),
            ],
            OntarioBusinessDays.Holidays(2026).OrderBy(h => h.Key).Select(h => (h.Key, h.Value)));
    }

    [Fact]
    public void AHolidayOnAWeekend_MovesAsSection88Says()
    {
        // s. 88(3): New Year's Day on a Sunday (2023): the Monday too.
        Assert.Equal("New Year's Day (observed)", OntarioBusinessDays.Holidays(2023)[new DateOnly(2023, 1, 2)]);
        // s. 88(4): July 1 on a Sunday (2029): Canada Day is July 2.
        Assert.Equal("Canada Day", OntarioBusinessDays.Holidays(2029)[new DateOnly(2029, 7, 2)]);
        Assert.False(OntarioBusinessDays.Holidays(2029).ContainsKey(new DateOnly(2029, 7, 1)));
        // s. 88(5): Christmas on a Saturday (2027): the Monday; on a Sunday (2022): the Tuesday.
        Assert.Equal("Christmas Day (observed)", OntarioBusinessDays.Holidays(2027)[new DateOnly(2027, 12, 27)]);
        Assert.Equal("Christmas Day (observed)", OntarioBusinessDays.Holidays(2022)[new DateOnly(2022, 12, 27)]);
        // Easter moves each year.
        Assert.Equal(
            [new DateOnly(2024, 3, 31), new DateOnly(2025, 4, 20), new DateOnly(2026, 4, 5), new DateOnly(2027, 3, 28)],
            new[] { 2024, 2025, 2026, 2027 }.Select(OntarioBusinessDays.EasterSunday));
    }

    [Fact]
    public void ThePosting_StaysUpFor10BusinessDays_AfterTheDayItGoesUp()
    {
        Assert.True(OntarioBusinessDays.IsBusinessDay(new DateOnly(2026, 12, 10)));
        Assert.False(OntarioBusinessDays.IsBusinessDay(new DateOnly(2026, 12, 12)));
        Assert.False(OntarioBusinessDays.IsBusinessDay(new DateOnly(2026, 12, 25)));

        // Up on Thursday, December 10, 2026: two weeks of weekdays, to Thursday the 24th.
        Assert.Equal(new DateOnly(2026, 12, 24), OntarioBusinessDays.PostingLastDay(new DateOnly(2026, 12, 10)));
        // Up on Saturday, December 12: the days count from Monday, and Christmas isn't one, so to Monday the 28th.
        Assert.Equal(new DateOnly(2026, 12, 28), OntarioBusinessDays.PostingLastDay(new DateOnly(2026, 12, 12)));
        // Up on Friday, December 18: Christmas and New Year's Day aren't counted, so to Tuesday, January 5, 2027.
        Assert.Equal(new DateOnly(2027, 1, 5), OntarioBusinessDays.PostingLastDay(new DateOnly(2026, 12, 18)));
        Assert.Equal(
            [(new DateOnly(2026, 12, 25), "Christmas Day"), (new DateOnly(2027, 1, 1), "New Year's Day")],
            OntarioBusinessDays.HolidaysBetween(new DateOnly(2026, 12, 19), new DateOnly(2027, 1, 5)));
    }
}
