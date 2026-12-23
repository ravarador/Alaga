using System.Globalization;
using System.Text;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.3, task 3, in a real browser with the demo data: the 1.3 checklist's item "Upload
/// this week's menu; lunch pre-fills and the educator only picks how much was eaten". The demo
/// clock puts the site at noon on a day no other test uses; the director uploads that week's menu,
/// and on the tablet a child's lunch comes pre-filled. The clock is the whole test site's, so the
/// test always puts it back.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class MenuScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private const string DirectorEmail = "director@demo.alaga.test";

    private static readonly string[] Days = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

    private IPlaywright playwright = null!;
    private IBrowser browser = null!;

    public async Task InitializeAsync()
    {
        var exitCode = Microsoft.Playwright.Program.Main(["install", "chromium"]);
        Assert.Equal(0, exitCode);
        playwright = await Playwright.CreateAsync();
        browser = await playwright.Chromium.LaunchAsync(new() { Args = ["--no-proxy-server"] });
    }

    public async Task DisposeAsync()
    {
        await browser.DisposeAsync();
        playwright.Dispose();
    }

    private static string LunchOn(string day) => $"{day} lunch: chicken, rice and peas";

    [Fact]
    public async Task UploadThisWeeksMenu_ThenLunchPreFills_AndTheEducatorPicksOnlyHowMuchWasEaten()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            // Four days from now at noon, a day no other test uses.
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(4);
            await office.GotoAsync(WebUrl("/app/demo-clock"));
            await office.GetByLabel("Date").FillAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await office.GetByLabel("Time").FillAsync("12:00");
            await office.GetByRole(AriaRole.Button, new() { Name = "Set the clock" }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("demo-clock-status")).ToHaveTextAsync("Clock set.");

            await office.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Menus" }).ClickAsync();
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            var monday = day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
            await Assertions.Expect(office.GetByTestId("menu-week")).ToHaveTextAsync(
                $"Week of Monday, {monday.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)} (this week)");

            // A file with a mistake is refused, line by line, and fills in nothing.
            await Upload(office, "Day,Lunch\r\nFunday,Soup\r\n");
            await Assertions.Expect(office.GetByTestId("menu-problems")).ToContainTextAsync(
                "Line 2: \"Funday\" isn't a day. Write a day of the week, such as Monday, or a date, such as");
            await Assertions.Expect(LunchInput(office, day)).ToHaveValueAsync("");

            // The week's menu, from a spreadsheet.
            var csv = new StringBuilder("Day,Morning snack,Lunch,Afternoon snack\r\n");
            foreach (var name in Days)
            {
                csv.Append($"{name},Banana,\"{LunchOn(name)}\",Apple slices\r\n");
            }
            await Upload(office, csv.ToString());
            await Assertions.Expect(office.GetByTestId("menu-status")).ToHaveTextAsync("menu.csv filled in 21 meals. Check the table, then save the menu.");
            await Assertions.Expect(LunchInput(office, day)).ToHaveValueAsync(LunchOn(day.DayOfWeek.ToString()));
            await Assertions.Expect(office.GetByTestId("menu-unsaved")).ToBeVisibleAsync();
            // Typed on two lines, a meal is kept on one, as the tablet and the printed menu show it.
            await MealInput(office, "Afternoon snack", day).FillAsync("Apple slices\n with cheese ");
            await MealInput(office, "Afternoon snack", day).BlurAsync();
            await office.GetByRole(AriaRole.Button, new() { Name = "Save the menu" }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("menu-status")).ToHaveTextAsync("Menu saved. The classroom tablets show today's menu when a meal is added.");

            // Saved: it's there after a reload.
            await office.ReloadAsync();
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            await Assertions.Expect(LunchInput(office, day)).ToHaveValueAsync(LunchOn(day.DayOfWeek.ToString()));
            await Assertions.Expect(MealInput(office, "Afternoon snack", day)).ToHaveValueAsync("Apple slices with cheese");

            // On the tablet at noon, a meal for Chloe starts as today's lunch.
            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Chloe Gagnon" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Chloe Gagnon" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Add an entry" }).ClickAsync();
            await Assertions.Expect(tablet.GetByLabel("Which meal")).ToHaveValueAsync("Lunch");
            await Assertions.Expect(tablet.GetByLabel("Food (optional)")).ToHaveValueAsync(LunchOn(day.DayOfWeek.ToString()));
            await Assertions.Expect(tablet.GetByTestId("menu-prefilled")).ToHaveTextAsync("From today's menu.");
            await tablet.GetByLabel("How much was eaten").SelectOptionAsync(new SelectOptionValue { Label = "Most" });
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-text")).ToHaveTextAsync($"Lunch: {LunchOn(day.DayOfWeek.ToString())}. Ate most.");
            await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);
        }
        finally
        {
            await office.GotoAsync(WebUrl("/app/demo-clock"));
            var reset = office.GetByRole(AriaRole.Button, new() { Name = "Back to the real time" });
            if (await reset.CountAsync() > 0)
            {
                await reset.ClickAsync();
                await Assertions.Expect(office.GetByTestId("demo-clock-status")).ToHaveTextAsync("The clock shows the real time again.");
            }
        }
    }

    [Fact]
    public async Task TheTemplate_Downloads_AndEducatorsDontSeeMenus()
    {
        var office = await SignedInAsync(DirectorEmail);
        await office.GotoAsync(WebUrl("/app/menus"));
        var download = await office.RunAndWaitForDownloadAsync(() => office.GetByTestId("menu-template-link").ClickAsync());
        Assert.Equal("alaga-menu-template.csv", download.SuggestedFilename);
        var text = await File.ReadAllTextAsync((await download.PathAsync())!);
        Assert.StartsWith("Day,Breakfast,Morning snack,Lunch,Afternoon snack,Dinner", text.TrimStart('﻿'));

        var educator = await SignedInAsync("educator@demo.alaga.test");
        await Assertions.Expect(educator.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Menus" })).ToHaveCountAsync(0);
        await educator.GotoAsync(WebUrl("/app/menus"));
        await Assertions.Expect(educator.GetByRole(AriaRole.Heading, new() { Name = "Menus" })).ToHaveCountAsync(0);
        var response = await educator.APIRequest.GetAsync(WebUrl("/app/menus/template.csv"), new() { MaxRedirects = 0 });
        Assert.NotEqual(200, response.Status);
    }

    private static ILocator LunchInput(IPage office, DateOnly day) => MealInput(office, "Lunch", day);

    private static ILocator MealInput(IPage office, string meal, DateOnly day) =>
        office.GetByLabel($"{meal} on {day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture)}", new() { Exact = true });

    private static async Task Upload(IPage office, string csv) =>
        await office.GetByLabel("Choose the file").SetInputFilesAsync(new FilePayload
        {
            Name = "menu.csv", MimeType = "text/csv", Buffer = Encoding.UTF8.GetBytes(csv),
        });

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

    private async Task<IPage> RegisteredTabletAsync()
    {
        var page = await SignedInAsync(DirectorEmail);
        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Tablet name").FillAsync("Menu tablet");
        await page.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));
        return page;
    }

    private static async Task UnlockAsync(IPage tablet, string staffName, string pin)
    {
        await tablet.GetByLabel(staffName).CheckAsync();
        await tablet.GetByLabel("Your PIN").FillAsync(pin);
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
        await tablet.WaitForURLAsync(url => url.EndsWith("/tablet/home"));
        await Assertions.Expect(tablet.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(tablet.GetByTestId("tablet-unlocked-as")).ToHaveTextAsync(staffName);
    }

    private static ILocator Tab(IPage page, string room) => page.GetByTestId("room-tab").Filter(new() { HasText = room });

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
