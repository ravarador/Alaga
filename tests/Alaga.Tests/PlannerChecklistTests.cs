using System.Globalization;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Alaga.Web.Planner;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.2, task 3: the 3.2 checklist in a real browser, with the demo data alone (no setting
/// up). (1) The demo educator opens the Planner: Busy Bees' next week shows the demo plan, and they
/// plan one more activity. (2) With the demo clock on a weekday no other test uses (22 to 24 days
/// on), Liam checks in Maya and Aria on the tablet; the educator plans an activity for today and
/// marks it done for both; on the tablet it is in each one's report, and Liam changes Maya's alone.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class PlannerChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private const string DirectorEmail = "director@demo.alaga.test";

    private const string EducatorEmail = "educator@demo.alaga.test";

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
    public async Task TheMilestone32Checklist_WithTheDemoDataAlone()
    {
        // (1) Next week's plan for Busy Bees: the demo plan, and one more.
        var educator = await SignedInAsync(EducatorEmail);
        var week = await OpenPlannerAsync(educator);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var nextMonday = PlannerRules.MondayOf(today).AddDays(7);
        await Assertions.Expect(week.GetByTestId("planner-heading")).ToHaveTextAsync($"Busy Bees: {PlannerRules.WeekOf(nextMonday)}");
        foreach (var demo in DemoData.PlannedActivities)
        {
            var column = week.GetByRole(AriaRole.Region, new() { Name = PlannerRules.Day(nextMonday.AddDays(demo.Weekday)) });
            await Assertions.Expect(column.GetByTestId("planned-activity-title").Filter(new() { HasText = demo.Title })).ToHaveCountAsync(1);
        }
        var friday = nextMonday.AddDays(4);
        await PlanAsync(week, friday, "Sand play", "Expression");
        await Assertions.Expect(week.GetByTestId("planner-status")).ToHaveTextAsync($"Planned Sand play for {PlannerRules.Day(friday)}.");
        await Assertions.Expect(week.GetByRole(AriaRole.Region, new() { Name = PlannerRules.Day(friday) }).GetByTestId("planned-activity-title"))
            .ToHaveTextAsync(["Building a block road", "Sand play"]);

        var office = await SignedInAsync(DirectorEmail);
        try
        {
            // (2) On its day, marked done for the children who took part.
            var day = today.AddDays(22);
            while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                day = day.AddDays(1);
            }
            office = await MoveClockAsync(office, day, "10:00");
            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Busy Bees" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Maya Santos" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Aria Chen" }).ClickAsync();
            await Assertions.Expect(Tab(tablet, "Busy Bees").GetByTestId("room-count")).ToHaveTextAsync("2");
            await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);

            educator = await SignedInAsync(EducatorEmail);
            week = await OpenPlannerAsync(educator);
            await week.GetByRole(AriaRole.Button, new() { Name = "This week" }).ClickAsync();
            await Assertions.Expect(week.GetByTestId("planner-heading")).ToHaveTextAsync($"Busy Bees: {PlannerRules.WeekOf(PlannerRules.MondayOf(day))}");
            await PlanAsync(week, day, "Bubble painting", "Expression");
            var column = week.GetByRole(AriaRole.Region, new() { Name = PlannerRules.Day(day) });
            await column.GetByRole(AriaRole.Button, new() { Name = "Mark Bubble painting done" }).ClickAsync();
            var done = column.GetByTestId("planner-done-form");
            await Assertions.Expect(done.GetByRole(AriaRole.Checkbox)).ToHaveCountAsync(2);
            await Assertions.Expect(done.GetByLabel("Maya Santos")).ToBeCheckedAsync();
            await Assertions.Expect(done.GetByLabel("Aria Chen")).ToBeCheckedAsync();
            await done.GetByRole(AriaRole.Button, new() { Name = "Put it in their reports" }).ClickAsync();
            await Assertions.Expect(week.GetByTestId("planner-status")).ToHaveTextAsync("Bubble painting is done, and in the reports of Aria Chen, Maya Santos.");

            // On the tablet: in each one's report; Maya's is changed and Aria's stays.
            await tablet.ReloadAsync();
            await Assertions.Expect(tablet.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Maya Santos" }).ClickAsync();
            var report = tablet.GetByTestId("report");
            await Assertions.Expect(report.GetByTestId("report-text")).ToHaveTextAsync("Activity: Bubble painting");
            await report.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Change the activity at ") }).ClickAsync();
            await report.GetByLabel("What they did").FillAsync("Bubble painting: Maya chased the big bubbles");
            await report.GetByRole(AriaRole.Button, new() { Name = "Save the change" }).ClickAsync();
            await Assertions.Expect(report.GetByTestId("report-text")).ToHaveTextAsync("Activity: Bubble painting: Maya chased the big bubbles");
            await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Close the report" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Aria Chen" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report").GetByTestId("report-text")).ToHaveTextAsync("Activity: Bubble painting");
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

    private static async Task<ILocator> OpenPlannerAsync(IPage page)
    {
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.GetByRole(AriaRole.Navigation, new() { Name = "Main menu" }).GetByRole(AriaRole.Link, new() { Name = "Planner" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Planner");
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#planner-room option:checked")).ToHaveTextAsync($"{DemoData.CentreName} · Busy Bees");
        return page.GetByTestId("planner-week");
    }

    private static async Task PlanAsync(ILocator week, DateOnly day, string title, string foundation)
    {
        var form = week.GetByTestId("planner-form");
        await form.Locator("#planner-day").SelectOptionAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await form.Locator("#planner-title").FillAsync(title);
        await form.GetByLabel(foundation).CheckAsync();
        await form.GetByRole(AriaRole.Button, new() { Name = "Add to the plan" }).ClickAsync();
        await Assertions.Expect(form.Locator("#planner-title")).ToHaveValueAsync("");
    }

    /// <summary>Moves the demo clock, then signs in again: weeks on, the earlier sign-in has expired.</summary>
    private async Task<IPage> MoveClockAsync(IPage office, DateOnly day, string time)
    {
        await office.GotoAsync(WebUrl("/app/demo-clock"));
        await office.GetByLabel("Date").FillAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await office.GetByLabel("Time").FillAsync(time);
        await office.GetByRole(AriaRole.Button, new() { Name = "Set the clock" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("demo-clock-status").Or(office.GetByRole(AriaRole.Heading, new() { Name = "Sign in" }))).ToBeVisibleAsync();
        var again = await SignedInAsync(DirectorEmail);
        await Assertions.Expect(again.GetByTestId("demo-clock-banner"))
            .ToContainTextAsync(day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture));
        return again;
    }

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

    /// <summary>The director registers a new browser as a tablet at the demo centre; it shows the lock screen.</summary>
    private async Task<IPage> RegisteredTabletAsync()
    {
        var page = await SignedInAsync(DirectorEmail);
        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Tablet name").FillAsync("Checklist 3.2 tablet");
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
