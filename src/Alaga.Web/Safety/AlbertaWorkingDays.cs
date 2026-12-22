namespace Alaga.Web.Safety;

/// <summary>
/// Alberta's general holidays and working days, for the written incident report: "Within two working
/// days of the incident's occurrence" (Child care licensing handbook, September 2025, Part 3).
/// <para>
/// The nine general holidays and how each date is set are from alberta.ca, "Alberta general holidays"
/// (read Dec 22, 2026). The handbook doesn't say what a working day is. Alaga reads it as a weekday
/// that isn't one of them (Claude's reading, listed for Ravni). The optional holidays on that page
/// (Easter Monday, Heritage Day, the National Day for Truth and Reconciliation and Boxing Day) are
/// working days here, so the day shown is never later than the province could mean.
/// </para>
/// </summary>
public static class AlbertaWorkingDays
{
    /// <summary>A year's general holidays, with their names.</summary>
    public static IReadOnlyDictionary<DateOnly, string> Holidays(int year)
    {
        var july1 = new DateOnly(year, 7, 1);
        return new Dictionary<DateOnly, string>
        {
            [new DateOnly(year, 1, 1)] = "New Year's Day",
            [OntarioBusinessDays.NthMonday(year, 2, 3)] = "Alberta Family Day",
            [OntarioBusinessDays.EasterSunday(year).AddDays(-2)] = "Good Friday",
            [OntarioBusinessDays.MondayBefore(new DateOnly(year, 5, 25))] = "Victoria Day",
            [july1.DayOfWeek == DayOfWeek.Sunday ? july1.AddDays(1) : july1] = "Canada Day",
            [OntarioBusinessDays.NthMonday(year, 9, 1)] = "Labour Day",
            [OntarioBusinessDays.NthMonday(year, 10, 2)] = "Thanksgiving Day",
            [new DateOnly(year, 11, 11)] = "Remembrance Day",
            [new DateOnly(year, 12, 25)] = "Christmas Day",
        };
    }

    /// <summary>A weekday that isn't a general holiday.</summary>
    public static bool IsWorkingDay(DateOnly day) =>
        day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !Holidays(day.Year).ContainsKey(day);

    /// <summary>The working day that comes <paramref name="count"/> working days after <paramref name="day"/>, which isn't counted itself.</summary>
    public static DateOnly After(DateOnly day, int count)
    {
        for (var counted = 0; counted < count;)
        {
            day = day.AddDays(1);
            if (IsWorkingDay(day))
            {
                counted++;
            }
        }
        return day;
    }
}
