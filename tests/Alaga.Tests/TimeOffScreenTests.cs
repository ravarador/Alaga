using System.Globalization;
using Alaga.Data.Demo;
using Alaga.Web.Planner;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.4, task 5, in a real browser with the demo data: the director plans Sam's shift in
/// two weeks; Sam, on a tablet unlocked with his PIN, asks for that Monday and Tuesday off; the
/// director approves it on the schedule, which then shows the time off and Sam's shift on it as a
/// gap; the tablet shows it approved. The weeks are two ahead, which no other demo test plans.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class TimeOffScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private const string DirectorEmail = "director@demo.alaga.test";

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
    public async Task Sam_AsksForTimeOff_TheDirectorApprovesIt_AndHisShiftIsAGap()
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var monday = PlannerRules.MondayOf(today).AddDays(14);
        var tuesday = monday.AddDays(1);
        var days = $"{PlannerRules.Day(monday)} to {PlannerRules.Day(tuesday)}";

        // The director plans Sam's Tuesday in two weeks.
        var office = await SignedInAsync(DirectorEmail);
        await office.GotoAsync(WebUrl("/app/schedule"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await office.GetByRole(AriaRole.Button, new() { Name = "Week after →" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("schedule-heading")).ToContainTextAsync(PlannerRules.WeekOf(monday));
        var form = office.GetByTestId("schedule-form");
        await form.Locator("#schedule-staff").SelectOptionAsync(new SelectOptionValue { Label = "Sam Rivera" });
        await form.Locator("#schedule-day").SelectOptionAsync(new SelectOptionValue { Label = PlannerRules.Day(tuesday) });
        await form.Locator("#schedule-room").SelectOptionAsync(new SelectOptionValue { Label = "Busy Bees" });
        await form.GetByLabel("Starts").FillAsync("09:00");
        await form.GetByLabel("Ends").FillAsync("13:00");
        await form.GetByLabel("Unpaid break, in minutes").FillAsync("0");
        await form.GetByRole(AriaRole.Button, new() { Name = "Add the shift" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("schedule-status")).ToHaveTextAsync($"Added Sam Rivera's shift on {PlannerRules.Day(tuesday)}.");
        // The demo data has Jordan's request waiting; nothing of Sam's yet.
        var requests = office.GetByTestId("schedule-time-off-requests");
        var sams = requests.GetByTestId("schedule-request").Filter(new() { HasText = "Sam Rivera" });
        await Assertions.Expect(requests.GetByTestId("schedule-request").Filter(new() { HasText = "Jordan Lee" })).ToHaveCountAsync(1);
        await Assertions.Expect(sams).ToHaveCountAsync(0);

        // Sam asks on the tablet. A last day before the first is refused.
        var tablet = await RegisteredTabletAsync();
        await UnlockAsync(tablet, "Sam Rivera", "1470");
        var timeOff = tablet.GetByTestId("time-off");
        await timeOff.Locator("summary").ClickAsync();
        await Assertions.Expect(timeOff.GetByTestId("time-off-none")).ToHaveTextAsync("You haven't asked for any time off to come.");
        await timeOff.GetByLabel("First day off").FillAsync(Iso(tuesday));
        await timeOff.GetByLabel("Last day off").FillAsync(Iso(monday));
        await timeOff.GetByRole(AriaRole.Button, new() { Name = "Ask for time off" }).ClickAsync();
        await Assertions.Expect(timeOff.GetByTestId("time-off-problems")).ToHaveTextAsync("The last day can't be before the first.");
        await timeOff.GetByLabel("First day off").FillAsync(Iso(monday));
        await timeOff.GetByLabel("Last day off").FillAsync(Iso(tuesday));
        await timeOff.GetByLabel("Note for the director (optional)").FillAsync("Exams");
        await timeOff.GetByRole(AriaRole.Button, new() { Name = "Ask for time off" }).ClickAsync();
        await Assertions.Expect(timeOff.GetByTestId("time-off-message")).ToHaveTextAsync($"Asked for {days}. The director will decide.");
        await Assertions.Expect(timeOff.GetByTestId("time-off-problems")).ToHaveCountAsync(0);
        await Assertions.Expect(timeOff.GetByTestId("time-off-request")).ToHaveTextAsync([$"{days}: Waiting for a decision (Exams)"]);
        await Assertions.Expect(timeOff.Locator("summary")).ToHaveTextAsync("Time off (1 waiting)");

        // The director approves it on the schedule, on any week.
        await office.ReloadAsync();
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(sams.GetByTestId("schedule-request-text")).ToHaveTextAsync($"Sam Rivera: {days}");
        await requests.GetByRole(AriaRole.Button, new() { Name = $"Approve Sam Rivera's time off, {days}" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("schedule-status")).ToHaveTextAsync($"Approved Sam Rivera's time off: {days}.");
        await Assertions.Expect(sams).ToHaveCountAsync(0);

        // In two weeks: the time off on both days, and his Tuesday shift a gap.
        await office.GetByRole(AriaRole.Button, new() { Name = "Week after →" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("schedule-heading")).ToContainTextAsync(PlannerRules.WeekOf(monday));
        ILocator Cell(DateOnly day) => office.GetByRole(AriaRole.Cell, new() { Name = $"Sam Rivera, {PlannerRules.Day(day)}", Exact = true });
        await Assertions.Expect(Cell(monday).GetByTestId("schedule-time-off")).ToHaveTextAsync("Time off");
        await Assertions.Expect(Cell(tuesday).GetByTestId("schedule-time-off")).ToHaveTextAsync("Time off");
        await Assertions.Expect(Cell(tuesday).GetByTestId("schedule-gap")).ToHaveTextAsync("Gap: on time off");
        await Assertions.Expect(Cell(monday.AddDays(2)).GetByTestId("schedule-time-off")).ToHaveCountAsync(0);
        await Assertions.Expect(requests.GetByTestId("schedule-approved-request")).ToHaveTextAsync([$"Sam Rivera: {days}"]);
        await Assertions.Expect(requests.GetByTestId("schedule-gaps")).ToContainTextAsync($"1 shift falls on approved time off");
        await Assertions.Expect(requests.GetByTestId("schedule-gaps")).ToContainTextAsync($"Sam Rivera, {PlannerRules.Day(tuesday)}");

        // A new shift on his time off is refused.
        await form.Locator("#schedule-staff").SelectOptionAsync(new SelectOptionValue { Label = "Sam Rivera" });
        await form.Locator("#schedule-day").SelectOptionAsync(new SelectOptionValue { Label = PlannerRules.Day(monday) });
        await form.GetByLabel("Starts").FillAsync("09:00");
        await form.GetByLabel("Ends").FillAsync("13:00");
        await form.GetByRole(AriaRole.Button, new() { Name = "Add the shift" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("schedule-problems")).ToHaveTextAsync($"Sam Rivera has time off on {PlannerRules.Day(monday)}.");

        // The tablet shows it approved, once reopened.
        await tablet.ReloadAsync();
        await Assertions.Expect(tablet.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await tablet.GetByTestId("time-off").Locator("summary").ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("time-off").GetByTestId("time-off-request")).ToHaveTextAsync([$"{days}: Approved (Exams)"]);
        await Assertions.Expect(tablet.GetByTestId("time-off").Locator("summary")).ToHaveTextAsync("Time off");
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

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
        await page.GetByLabel("Tablet name").FillAsync("Time off tablet");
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

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
