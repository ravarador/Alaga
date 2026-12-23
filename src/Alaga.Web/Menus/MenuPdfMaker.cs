using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared.Reports;
using Alaga.Web.Printing;

namespace Alaga.Web.Menus;

/// <summary>A centre's menu for some weeks, as it is now, to print and put up.</summary>
public sealed record MenuToPutUp(string CentreName, string TimeZoneId, IReadOnlyList<MenuWeek> Weeks);

/// <summary>
/// A centre's menu on paper (gaps in the plan, task 10), a page for each week, in letters that can be read on
/// a wall. Ontario has a centre put up the menus of this week and the next, with each substitution noted on
/// them (O. Reg. 137/15, s. 43(1)); Alberta's licensing handbook has the menus of all meals and snacks put up too.
/// </summary>
public static class MenuPdfMaker
{
    /// <summary>The columns: the day, and what is served.</summary>
    private static readonly float[] Columns = [150, 354];

    public static byte[] Make(MenuToPutUp menu, DateTimeOffset madeAtUtc)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return Paper.Draw(Pages(menu, madeAtUtc), Title(menu.Weeks[0]), menu.CentreName, madeAtUtc);
    }

    public static IReadOnlyList<PaperPage> Pages(MenuToPutUp menu, DateTimeOffset madeAtUtc)
    {
        ArgumentNullException.ThrowIfNull(menu);
        var paper = new Paper();
        foreach (var week in menu.Weeks)
        {
            if (week != menu.Weeks[0])
            {
                paper.NewPage();
            }
            paper.Add(Look.Title, Title(week));
            paper.Add(Look.Text, menu.CentreName);
            paper.Space(12);
            for (var day = week.Monday; day <= week.Monday.AddDays(6); day = day.AddDays(1))
            {
                if (Day(week, day) is { } rows)
                {
                    paper.AddRow(rows, Columns);
                }
            }
        }
        return paper.Finish(menu.CentreName, CentreTime.Zone(menu.TimeZoneId), madeAtUtc);
    }

    private static string Title(MenuWeek week) => Words.Of("Menu for the week of {0}", MenuFile.Week(week.Monday));

    /// <summary>A day's rows: what the calendar has for it, then each meal. Null for a weekend day with neither.</summary>
    private static List<(Look, string)[]>? Day(MenuWeek week, DateOnly day)
    {
        List<(Look Look, string Text)> said =
        [
            .. week.Calendar.Entries.Where(e => e.IsOn(day)).Select(e => (Look.Heading, CalendarWords.WithRooms(CalendarWords.What(e), e, week.Rooms))),
            .. MenuFile.Meals.Where(m => week.Food(day, m) is not null).Select(m => (Look.Large, Words.Of("{0}: {1}", ReportWords.Meal(m), week.Food(day, m)))),
        ];
        if (said.Count == 0)
        {
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                return null;
            }
            said.Add((Look.Text, Words.Of("Nothing on the menu yet")));
        }
        return said.Select((s, i) => new[] { (Look.Heading, i == 0 ? Dates.Format(day, "dddd, MMM d") : ""), s }).ToList();
    }
}
