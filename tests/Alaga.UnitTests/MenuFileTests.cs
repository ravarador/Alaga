using Alaga.Ratios;
using Alaga.Web.Children.Import;
using Alaga.Web.Menus;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.3, task 3: a week's menu read from a spreadsheet saved as CSV.</summary>
public class MenuFileTests
{
    private static readonly DateOnly Monday = new(2026, 12, 7);

    [Theory]
    [InlineData("2026-12-07", "2026-12-07")]
    [InlineData("2026-12-09", "2026-12-07")]
    [InlineData("2026-12-13", "2026-12-07")]
    [InlineData("2026-12-14", "2026-12-14")]
    public void AWeek_StartsOnMonday(string date, string monday)
    {
        Assert.Equal(DateOnly.Parse(monday), MenuFile.MondayOf(DateOnly.Parse(date)));
    }

    [Fact]
    public void TheTemplate_HasEveryMeal_AndTheWeekdays_AndReadsBackEmpty()
    {
        var template = MenuFile.Template();
        Assert.StartsWith("Day,Breakfast,Morning snack,Lunch,Afternoon snack,Dinner\r\nMonday,,,,,\r\n", template);

        var upload = MenuFile.Read(template, Monday);
        Assert.Empty(upload.Problems);
        Assert.Equal(25, upload.Cells.Count);
        Assert.All(upload.Cells, c => Assert.Null(c.Food));
    }

    [Fact]
    public void AWeek_ByDayNameOrDate_FillsItsMeals_AndSaysWhichColumnsWereIgnored()
    {
        const string text = """
            Day,Lunch,Afternoon snack,Notes
            Monday,"Chicken, rice and peas",Apple slices,Bring hats
            tue,Pasta with tomato sauce,,
            2026-12-09,Lentil soup,Crackers and cheese,
            """;

        var upload = MenuFile.Read(text, Monday);

        Assert.Empty(upload.Problems);
        Assert.Equal(["Notes"], upload.IgnoredColumns);
        Assert.Equal(
            [
                new MenuCell(Monday, MealKind.Lunch, "Chicken, rice and peas"),
                new MenuCell(Monday, MealKind.AfternoonSnack, "Apple slices"),
                new MenuCell(Monday.AddDays(1), MealKind.Lunch, "Pasta with tomato sauce"),
                new MenuCell(Monday.AddDays(1), MealKind.AfternoonSnack, null),
                new MenuCell(Monday.AddDays(2), MealKind.Lunch, "Lentil soup"),
                new MenuCell(Monday.AddDays(2), MealKind.AfternoonSnack, "Crackers and cheese"),
            ],
            upload.Cells);
    }

    [Fact]
    public void ExcelsSemicolons_AndItsWindowsCodePage_AreRead()
    {
        var bytes = System.Text.Encoding.Latin1.GetBytes("Date;Lunch\r\nFriday;Crêpes\r\n");

        var upload = MenuFile.Read(CsvFile.Decode(bytes), Monday);

        Assert.Equal([new MenuCell(Monday.AddDays(4), MealKind.Lunch, "Crêpes")], upload.Cells);
    }

    [Theory]
    [InlineData("", "The file is empty. Use the template: a Day column, then a column for each meal.")]
    [InlineData("Lunch\r\nPasta", "Line 1: the file has no Day column. Use the template: a Day column, then a column for each meal.")]
    [InlineData("Day,Notes\r\nMonday,x", "Line 1: the file has no meal columns. Name them Breakfast, Morning snack, Lunch, Afternoon snack, Dinner.")]
    [InlineData("Day,Lunch,lunch\r\nMonday,x,y", "Line 1: there are two Lunch columns.")]
    [InlineData("Day,Lunch", "The file has no days in it. Add a row for each day.")]
    public void AFileWithoutTheRightColumns_IsRefused(string text, string problem)
    {
        var upload = MenuFile.Read(text, Monday);

        Assert.Equal([problem], upload.Problems);
        Assert.Empty(upload.Cells);
    }

    [Fact]
    public void EachBadLine_IsNamed_AndNothingIsFilledIn()
    {
        var text = $"""
            Day,Lunch
            Monday,Pasta
            Funday,Soup
            2026-12-14,Stew
            Monday,Rice
            ,Bread
            Tuesday,{new string('x', 201)}
            Wednesday,Curry
            """;

        var upload = MenuFile.Read(text, Monday);

        Assert.Equal(
            [
                "Line 3: \"Funday\" isn't a day. Write a day of the week, such as Monday, or a date, such as 2026-12-07.",
                "Line 4: 2026-12-14 isn't in the week of December 7, 2026.",
                "Line 5: Monday is already on line 2.",
                "Line 6: the day is missing.",
                "Line 7: the lunch is longer than 200 characters.",
            ],
            upload.Problems);
        Assert.Empty(upload.Cells);
    }

    [Fact]
    public void AWeek_MustStartOnMonday()
    {
        Assert.Throws<ArgumentException>(() => MenuFile.Read("Day,Lunch", Monday.AddDays(1)));
    }

    [Fact]
    public void TheSampleMenu_ForTheChecklist_FillsAWeekdayWeek_WithNoProblems()
    {
        // Milestone 1.3, task 6: the sample file the 1.3 checklist uploads ("Upload this week's menu").
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "sample-menu-week.csv"));

        var upload = MenuFile.Read(text, Monday);

        Assert.Empty(upload.Problems);
        Assert.Empty(upload.IgnoredColumns);
        Assert.Equal(15, upload.Cells.Count(c => c.Food is not null));
        Assert.Equal(
            ["Chicken and vegetable soup, bread roll", "Pasta with tomato sauce, green beans", "Rice with lentil curry, cucumber",
             "Fish cakes, mashed potato and peas", "Bean and cheese quesadilla, salsa, corn"],
            upload.Cells.Where(c => c.Meal == MealKind.Lunch).OrderBy(c => c.Date).Select(c => c.Food));
        Assert.All(upload.Cells, c => Assert.InRange(c.Date, Monday, Monday.AddDays(4)));
        // Maya, in the demo data, has a severe peanut allergy: the sample menu has no nuts.
        Assert.DoesNotContain(upload.Cells, c => c.Food is { } food && food.Contains("nut", StringComparison.OrdinalIgnoreCase));
    }
}
