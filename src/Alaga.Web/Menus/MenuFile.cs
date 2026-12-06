using System.Globalization;
using System.Text;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Shared.Reports;
using Alaga.Web.Children.Import;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Menus;

/// <summary>One meal on one day of a week's menu; no food means nothing is served.</summary>
public sealed record MenuCell(DateOnly Date, MealKind Meal, string? Food);

/// <summary>
/// A week's menu read from a spreadsheet: the meals it fills in, and what is wrong with it, by line
/// number. A file with problems fills in nothing.
/// </summary>
public sealed record MenuUpload(IReadOnlyList<MenuCell> Cells, IReadOnlyList<string> Problems, IReadOnlyList<string> IgnoredColumns);

/// <summary>
/// A week's menu as a spreadsheet saved as CSV (Milestone 1.3, task 3): one row per day, a "Day"
/// column with the day of the week (Monday) or the date (2026-12-07), and one column per meal,
/// named as the tablet names it (Breakfast, Morning snack, Lunch, Afternoon snack, Dinner). Meal
/// columns may be left out; an empty cell serves nothing.
/// </summary>
public static class MenuFile
{
    /// <summary>The largest file taken: a week's menu is a few kilobytes.</summary>
    public const long MaxBytes = 256 * 1024;

    public const string DayColumn = "Day";

    public static IReadOnlyList<MealKind> Meals { get; } = Enum.GetValues<MealKind>();

    /// <summary>The template: the headings, and a row for each weekday to fill in.</summary>
    public static string Template()
    {
        var text = new StringBuilder();
        text.Append(DayColumn);
        foreach (var meal in Meals)
        {
            text.Append(',').Append(ReportWords.Meal(meal));
        }
        text.Append("\r\n");
        foreach (var day in new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday" })
        {
            text.Append(day).Append(',', Meals.Count).Append("\r\n");
        }
        return text.ToString();
    }

    /// <summary>The Monday of the week a date is in: menus run Monday to Sunday.</summary>
    public static DateOnly MondayOf(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    public static MenuUpload Read(string text, DateOnly monday)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (monday.DayOfWeek != DayOfWeek.Monday)
        {
            throw new ArgumentException("A menu week starts on a Monday.", nameof(monday));
        }

        var rows = CsvFile.Read(text);
        if (rows.Count == 0)
        {
            return Fail(Words.Of("The file is empty. Use the template: a Day column, then a column for each meal."));
        }

        var header = rows[0].Cells;
        var dayColumn = -1;
        var mealColumns = new List<(int Column, MealKind Meal)>();
        var ignored = new List<string>();
        for (var i = 0; i < header.Count; i++)
        {
            var name = header[i];
            if (name.Length == 0)
            {
                continue;
            }
            if (Same(name, DayColumn) || Same(name, "Date"))
            {
                dayColumn = dayColumn < 0 ? i : dayColumn;
            }
            else if (MealNamed(name) is { } meal)
            {
                if (mealColumns.Any(c => c.Meal == meal))
                {
                    return Fail(Words.Of("Line 1: there are two {0} columns.", ReportWords.Meal(meal)));
                }
                mealColumns.Add((i, meal));
            }
            else
            {
                ignored.Add(name);
            }
        }
        if (dayColumn < 0)
        {
            return Fail(Words.Of("Line 1: the file has no Day column. Use the template: a Day column, then a column for each meal."));
        }
        if (mealColumns.Count == 0)
        {
            return Fail(Words.Of("Line 1: the file has no meal columns. Name them {0}.", string.Join(", ", Meals.Select(ReportWords.Meal))));
        }

        var problems = new List<string>();
        var cells = new List<MenuCell>();
        var seen = new Dictionary<DateOnly, int>();
        foreach (var row in rows.Skip(1))
        {
            var dayText = Cell(row, dayColumn);
            if (DayIn(dayText, monday) is not { } date)
            {
                problems.Add(dayText.Length == 0
                    ? Words.Of("Line {0}: the day is missing.", row.Line)
                    : DateOnly.TryParseExact(dayText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                        ? Words.Of("Line {0}: {1} isn't in the week of {2}.", row.Line, dayText, Week(monday))
                        : Words.Of("Line {0}: \"{1}\" isn't a day. Write a day of the week, such as Monday, or a date, such as {2}.", row.Line, dayText, monday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
                continue;
            }
            if (seen.TryGetValue(date, out var earlier))
            {
                problems.Add(Words.Of("Line {0}: {1} is already on line {2}.", row.Line, Dates.DayName(date.DayOfWeek), earlier));
                continue;
            }
            seen[date] = row.Line;
            foreach (var (column, meal) in mealColumns)
            {
                var food = Cell(row, column);
                if (food.Length > MenuItem.MaxFoodLength)
                {
                    problems.Add(Words.Of("Line {0}: the {1} is longer than {2} characters.", row.Line, ReportWords.Meal(meal).ToLowerInvariant(), MenuItem.MaxFoodLength));
                    continue;
                }
                cells.Add(new MenuCell(date, meal, food.Length == 0 ? null : food));
            }
        }
        if (problems.Count == 0 && cells.Count == 0)
        {
            problems.Add(Words.Of("The file has no days in it. Add a row for each day."));
        }
        return problems.Count > 0 ? new MenuUpload([], problems, ignored) : new MenuUpload(cells, [], ignored);
    }

    /// <summary>"December 7, 2026": how the page names a week, by its Monday.</summary>
    public static string Week(DateOnly monday) => Dates.Format(monday, "MMMM d, yyyy");

    private static MenuUpload Fail(string problem) => new([], [problem], []);

    private static string Cell(CsvRow row, int column) => column < row.Cells.Count ? row.Cells[column] : "";

    private static bool Same(string a, string b) => string.Equals(Squash(a), Squash(b), StringComparison.OrdinalIgnoreCase);

    private static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_'));

    private static MealKind? MealNamed(string name)
    {
        foreach (var meal in Meals)
        {
            if (Same(name, ReportWords.Meal(meal)) || Same(name, meal.ToString()))
            {
                return meal;
            }
        }
        return null;
    }

    /// <summary>The date of a day in the week: a day of the week in English, in full or as three letters, or a date in the week.</summary>
    private static DateOnly? DayIn(string text, DateOnly monday)
    {
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date >= monday && date <= monday.AddDays(6) ? date : null;
        }
        for (var offset = 0; offset < 7; offset++)
        {
            var day = monday.AddDays(offset);
            var name = day.DayOfWeek.ToString();
            if (Same(text, name) || Same(text, name[..3]))
            {
                return day;
            }
        }
        return null;
    }
}
