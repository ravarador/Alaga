using Alaga.Data.Entities;
using Alaga.Web.Safety;

namespace Alaga.Web.CentreCalendars;

/// <summary>A holiday a centre may close for, on the weekday it closes.</summary>
/// <param name="Name">In English, as the calendar keeps it. <see cref="Alaga.Ratios.CalendarWords.Title"/> puts it in the reader's language.</param>
/// <param name="IsPublic">Whether the province's employment law makes it a holiday. The others are up to each centre.</param>
public sealed record Holiday(DateOnly Day, string Name, bool IsPublic);

/// <summary>
/// The holidays a director can put in the calendar at once (gaps in the plan, task 7).
/// <para>
/// Ontario's nine public holidays are those of the province's guide to the Employment Standards Act,
/// "Public holidays" (ontario.ca, read on December 23, 2026). The guide says that employers don't have to
/// give Easter Sunday, the first Monday in August or Remembrance Day. Alberta's nine general holidays, and
/// the optional ones (Easter Monday, Heritage Day, the National Day for Truth and Reconciliation and Boxing
/// Day), are those of "Alberta general holidays" (alberta.ca, read on December 22, 2026).
/// </para>
/// <para>
/// No rule says which day a centre closes for a holiday on a weekend. Alaga offers the next weekday that
/// isn't a holiday itself, as centres do, and the director can change it.
/// </para>
/// </summary>
public static class HolidayList
{
    /// <summary>The holidays from a day on, until the same day a year later, in order.</summary>
    public static IReadOnlyList<Holiday> Ahead(string province, DateOnly from) =>
        [.. Enumerable.Range(from.Year, 2).SelectMany(year => Of(province, year)).Where(h => from <= h.Day && h.Day < from.AddYears(1))];

    /// <summary>A year's holidays, in order; none for a province Alaga doesn't know them of.</summary>
    public static IReadOnlyList<Holiday> Of(string province, int year)
    {
        var placed = new List<Holiday>();
        // A public holiday gets its weekday before one the centre may choose.
        foreach (var holiday in ByDate(province, year).OrderByDescending(h => h.IsPublic).ThenBy(h => IsWeekend(h.Day)).ThenBy(h => h.Day))
        {
            var day = holiday.Day;
            while (IsWeekend(day) || placed.Any(p => p.Day == day))
            {
                day = day.AddDays(1);
            }
            placed.Add(day == holiday.Day ? holiday : holiday with { Day = day, Name = $"{holiday.Name} (observed)" });
        }
        return [.. placed.OrderBy(h => h.Day)];
    }

    /// <summary>A year's holidays on the dates they fall on, weekends too.</summary>
    private static IEnumerable<Holiday> ByDate(string province, int year)
    {
        if (province is not (Provinces.Ontario or Provinces.Alberta))
        {
            return [];
        }
        var easter = OntarioBusinessDays.EasterSunday(year);
        var isOntario = province == Provinces.Ontario;
        return
        [
            new(new DateOnly(year, 1, 1), "New Year's Day", IsPublic: true),
            new(OntarioBusinessDays.NthMonday(year, 2, 3), "Family Day", IsPublic: true),
            new(easter.AddDays(-2), "Good Friday", IsPublic: true),
            new(easter.AddDays(1), "Easter Monday", IsPublic: false),
            new(OntarioBusinessDays.MondayBefore(new DateOnly(year, 5, 25)), "Victoria Day", IsPublic: true),
            new(new DateOnly(year, 7, 1), "Canada Day", IsPublic: true),
            new(OntarioBusinessDays.NthMonday(year, 8, 1), isOntario ? "Civic Holiday" : "Heritage Day", IsPublic: false),
            new(OntarioBusinessDays.NthMonday(year, 9, 1), "Labour Day", IsPublic: true),
            new(new DateOnly(year, 9, 30), "National Day for Truth and Reconciliation", IsPublic: false),
            new(OntarioBusinessDays.NthMonday(year, 10, 2), "Thanksgiving Day", IsPublic: true),
            new(new DateOnly(year, 11, 11), "Remembrance Day", IsPublic: !isOntario),
            new(new DateOnly(year, 12, 25), "Christmas Day", IsPublic: true),
            new(new DateOnly(year, 12, 26), "Boxing Day", IsPublic: isOntario),
        ];
    }

    private static bool IsWeekend(DateOnly day) => day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
}
