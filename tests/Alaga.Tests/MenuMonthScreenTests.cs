using System.Globalization;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.6, task 1, in a real browser with the demo data: the director puts peanut butter on
/// next month's menu; the month shows it as a conflict with Maya's severe peanut allergy; the
/// director publishes the month; the demo parent, Maya's mother, opens Menu from My children and
/// sees the month with that meal flagged for Maya. The meal goes on a weekday in the middle of next
/// month, which no other test's menu uses.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class MenuMonthScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private IPlaywright playwright = null!;
    private IBrowser browser = null!;

    public async Task InitializeAsync()
    {
        Assert.Equal(0, Microsoft.Playwright.Program.Main(["install", "chromium"]));
        playwright = await Playwright.CreateAsync();
        browser = await playwright.Chromium.LaunchAsync(new() { Args = ["--no-proxy-server"] });
    }

    public async Task DisposeAsync()
    {
        await browser.DisposeAsync();
        playwright.Dispose();
    }

    [Fact]
    public async Task APeanutMeal_IsFlaggedForMaya_InTheOffice_AndForHerFamily_OncePublished()
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var nextMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(1);
        var day = nextMonth.AddDays(14);
        while (day.DayOfWeek != DayOfWeek.Wednesday)
        {
            day = day.AddDays(1);
        }
        var food = $"Peanut butter toast {Guid.NewGuid().ToString("N")[..4]}";
        var monthText = nextMonth.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("en-CA"));

        // The director enters the meal in its week.
        var office = await SignedInAsync("director@demo.alaga.test");
        await office.GotoAsync(WebUrl("/app/menus"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var weeks = (MondayOf(day).DayNumber - MondayOf(today).DayNumber) / 7;
        for (var i = 0; i < weeks; i++)
        {
            await office.GetByRole(AriaRole.Button, new() { Name = "Next week →" }).ClickAsync();
        }
        var lunch = office.GetByLabel($"Lunch on {day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture)}", new() { Exact = true });
        await lunch.FillAsync(food);
        await lunch.BlurAsync();
        await office.GetByRole(AriaRole.Button, new() { Name = "Save the menu" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("menu-status")).ToContainTextAsync("Menu saved.");

        // Next month shows the conflict with Maya's allergy, and isn't published yet.
        await office.GetByRole(AriaRole.Button, new() { Name = "Next month →" }).ClickAsync();
        var month = office.GetByTestId("menu-month");
        await Assertions.Expect(month.GetByRole(AriaRole.Heading, new() { Name = $"{monthText}: allergies and families" })).ToBeVisibleAsync();
        var conflict = month.GetByTestId("menu-conflict").Filter(new() { HasText = food });
        await Assertions.Expect(conflict).ToContainTextAsync($"{DemoData.Maya.FirstName} {DemoData.Maya.LastName} ({DemoData.ToddlerRoom.Name}): severe allergy, Peanuts");
        await Assertions.Expect(conflict).ToHaveClassAsync("severe");

        var publish = month.GetByRole(AriaRole.Button, new() { Name = $"Publish {monthText} to families" });
        if (await publish.CountAsync() > 0)
        {
            await publish.ClickAsync();
            await Assertions.Expect(office.GetByTestId("menu-status")).ToHaveTextAsync($"{monthText} is published. Families see it under My children, then Menu.");
        }
        await Assertions.Expect(month.GetByTestId("menu-published")).ToContainTextAsync("Published to families on");

        // Maya's mother sees the month with the meal flagged for Maya.
        var family = await SignedInAsync("parent@demo.alaga.test");
        await family.GotoAsync(WebUrl("/app/family"));
        await family.GetByTestId("family-menu-link").ClickAsync();
        var published = family.GetByTestId("family-menu-month").Filter(new() { HasText = monthText });
        await Assertions.Expect(published.GetByRole(AriaRole.Heading, new() { Name = $"{DemoData.CentreName}, {monthText}" })).ToBeVisibleAsync();
        await Assertions.Expect(published.GetByTestId("family-menu-conflict").Filter(new() { HasText = food })).ToContainTextAsync($"{DemoData.Maya.FirstName} {DemoData.Maya.LastName}: Peanuts");
        await Assertions.Expect(published.GetByTestId("family-menu-day").Filter(new() { HasText = food })).ToContainTextAsync("⚠");

        await office.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(office.GetByText($"Menu published to families: {monthText}").First).ToBeVisibleAsync();
    }

    private static DateOnly MondayOf(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));

    private async Task<IPage> SignedInAsync(string email)
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
