namespace Alaga.Web.Safety;

/// <summary>
/// Ontario's holidays and business days, for the posting period of a serious occurrence's
/// summary: "at least 10 business days" (O. Reg. 137/15, s. 38(1)(c)).
/// <para>
/// The holidays are the Legislation Act, 2006, s. 88(2) to (5) (e-Laws, read Dec 6, 2026): Sunday,
/// New Year's Day, Family Day, Good Friday, Easter Monday, Victoria Day, Canada Day, Labour Day,
/// Thanksgiving Day, Remembrance Day, Christmas Day and Boxing Day; the Monday after New Year's
/// Day when it falls on a Sunday; Canada Day on July 2 when July 1 is a Sunday; and the Monday
/// after Christmas when it falls on a Saturday, the Tuesday when on a Sunday. Family Day is the
/// third Monday of February (the Lieutenant Governor's proclamation, as Order in Council
/// 653/2026 describes it). Victoria Day (the Monday before May 25), Labour Day (the first Monday
/// of September) and Thanksgiving Day (the second Monday of October) are UNVERIFIED: their dates
/// are from a secondary source (Wikipedia, "Public holidays in Canada", read Dec 6, 2026), not the
/// statutes or proclamations that fix them. A day proclaimed a holiday for one year isn't known here.
/// </para>
/// <para>
/// The Act doesn't define a business day. Alaga reads it as a weekday that isn't a holiday
/// (Claude's reading, listed for Ravni).
/// </para>
/// </summary>
public static class OntarioBusinessDays
{
    /// <summary>s. 38(1)(c): at least 10 business days.</summary>
    public const int PostingBusinessDays = 10;

    /// <summary>A year's holidays other than Sundays, with their names.</summary>
    public static IReadOnlyDictionary<DateOnly, string> Holidays(int year)
    {
        var holidays = new Dictionary<DateOnly, string>();
        void Add(DateOnly day, string name) => holidays.TryAdd(day, name);

        var newYear = new DateOnly(year, 1, 1);
        Add(newYear, "New Year's Day");
        if (newYear.DayOfWeek == DayOfWeek.Sunday)
        {
            Add(newYear.AddDays(1), "New Year's Day (observed)");
        }
        Add(NthMonday(year, 2, 3), "Family Day");
        var easter = EasterSunday(year);
        Add(easter.AddDays(-2), "Good Friday");
        Add(easter.AddDays(1), "Easter Monday");
        Add(MondayBefore(new DateOnly(year, 5, 25)), "Victoria Day");
        var july1 = new DateOnly(year, 7, 1);
        Add(july1.DayOfWeek == DayOfWeek.Sunday ? july1.AddDays(1) : july1, "Canada Day");
        Add(NthMonday(year, 9, 1), "Labour Day");
        Add(NthMonday(year, 10, 2), "Thanksgiving Day");
        Add(new DateOnly(year, 11, 11), "Remembrance Day");
        var christmas = new DateOnly(year, 12, 25);
        Add(christmas, "Christmas Day");
        Add(new DateOnly(year, 12, 26), "Boxing Day");
        // s. 88(5): on a Saturday, the following Monday; on a Sunday, the following Tuesday. Both are December 27.
        if (christmas.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            Add(christmas.AddDays(2), "Christmas Day (observed)");
        }
        return holidays;
    }

    /// <summary>A weekday that isn't a holiday.</summary>
    public static bool IsBusinessDay(DateOnly day) =>
        day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !Holidays(day.Year).ContainsKey(day);

    /// <summary>
    /// The last day a summary posted on <paramref name="postedOn"/> must stay up: the 10th
    /// business day after the day it went up. The day it goes up isn't counted, as it may go up
    /// late in the day (Claude's reading, so the posting is never short).
    /// </summary>
    public static DateOnly PostingLastDay(DateOnly postedOn)
    {
        var day = postedOn;
        var counted = 0;
        while (counted < PostingBusinessDays)
        {
            day = day.AddDays(1);
            if (IsBusinessDay(day))
            {
                counted++;
            }
        }
        return day;
    }

    /// <summary>The holidays on weekdays between two days, both included, for the notice to name.</summary>
    public static IReadOnlyList<(DateOnly Day, string Name)> HolidaysBetween(DateOnly first, DateOnly last)
    {
        var found = new List<(DateOnly, string)>();
        for (var year = first.Year; year <= last.Year; year++)
        {
            found.AddRange(Holidays(year).Where(h => h.Key >= first && h.Key <= last && h.Key.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)).Select(h => (h.Key, h.Value)));
        }
        return found.OrderBy(h => h.Item1).ToList();
    }

    /// <summary>Easter Sunday in the Gregorian calendar (the anonymous Gregorian algorithm).</summary>
    public static DateOnly EasterSunday(int year)
    {
        var a = year % 19;
        var b = year / 100;
        var c = year % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = ((19 * a) + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + (2 * e) + (2 * i) - h - k) % 7;
        var m = (a + (11 * h) + (22 * l)) / 451;
        var month = (h + l - (7 * m) + 114) / 31;
        var dayOfMonth = ((h + l - (7 * m) + 114) % 31) + 1;
        return new DateOnly(year, month, dayOfMonth);
    }

    /// <summary>The month's <paramref name="n"/>th Monday. Alberta's holidays use it too (<see cref="AlbertaWorkingDays"/>).</summary>
    internal static DateOnly NthMonday(int year, int month, int n)
    {
        var first = new DateOnly(year, month, 1);
        var offset = ((int)DayOfWeek.Monday - (int)first.DayOfWeek + 7) % 7;
        return first.AddDays(offset + (7 * (n - 1)));
    }

    /// <summary>The last Monday before <paramref name="day"/>.</summary>
    internal static DateOnly MondayBefore(DateOnly day)
    {
        var back = ((int)day.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
        return day.AddDays(back == 0 ? -7 : -back);
    }
}
