using System.Globalization;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Alaga.Web.Planner;
using Alaga.Web.Schedule;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.4, task 7: the 3.4 checklist in a real browser, with the demo data alone (no setting
/// up). (1) The demo director opens next week's schedule, already planned, and sees the hours that
/// would break a ratio highlighted. (2) Grace clocks in and out on a tablet with her PIN, with a
/// break, and the director sees her on the clock. (3) Liam asks for next Thursday off on the
/// tablet; the director approves it and sees his shift that day as a gap; Jordan's demo request
/// waits. (4) The director exports the last pay period's timesheets, with Liam's missed clock out
/// named. An educator has no Schedule.
/// </summary>
[Collection(AspireAppCollection.Name)]
public partial class SchedulingChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheMilestone34Checklist_WithTheDemoDataAlone()
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var nextMonday = PlannerRules.MondayOf(today).AddDays(7);
        var thursday = nextMonday.AddDays(3);

        // (1) Next week's schedule, planned by the demo data, with the hours that break a ratio.
        var office = await SignedInAsync(DirectorEmail);
        await office.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await office.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Schedule" }).ClickAsync();
        await office.WaitForURLAsync(url => url.EndsWith("/app/schedule"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(office.GetByTestId("schedule-heading")).ToHaveTextAsync($"{DemoData.CentreName}: {PlannerRules.WeekOf(nextMonday)}");
        await Assertions.Expect(Cell(office, "Grace Mensah", nextMonday)).ToContainTextAsync("Busy Bees, 7:00 AM to 3:00 PM, 30 min break");
        await Assertions.Expect(Cell(office, "Rosa Bianchi", nextMonday)).ToContainTextAsync("No room, 9:00 AM to 2:00 PM");
        var check = office.GetByTestId("schedule-check");
        await Assertions.Expect(check.GetByTestId("schedule-check-summary")).ToHaveTextAsync(BreakingHours());
        // Sam is a student, so Little Explorers has nobody who counts.
        await Assertions.Expect(check.GetByTestId("schedule-check-problem").Filter(new() { HasText = "in Little Explorers" }).First).ToBeVisibleAsync();
        Assert.True(await check.Locator(".breach").CountAsync() > 0, "No hour is highlighted in the day's grid.");

        // (2) Grace clocks in, takes a break and clocks out on a tablet, with her PIN.
        var tablet = await RegisteredTabletAsync();
        await UnlockAsync(tablet, "Grace Mensah", "2580");
        var clock = tablet.GetByTestId("time-clock");
        await clock.GetByRole(AriaRole.Button, new() { Name = "Clock in" }).ClickAsync();
        await Assertions.Expect(clock.GetByTestId("time-clock-state")).ToHaveTextAsync(new Regex(@"^Clocked in since \d{1,2}:\d{2} (AM|PM)$"));
        var onTheClock = office.GetByTestId("schedule-on-the-clock");
        await onTheClock.GetByRole(AriaRole.Button, new() { Name = "Refresh" }).ClickAsync();
        await Assertions.Expect(onTheClock.GetByTestId("schedule-clocked-in")).ToContainTextAsync(["Grace Mensah: in since"]);
        await clock.GetByRole(AriaRole.Button, new() { Name = "Start a break" }).ClickAsync();
        await clock.GetByRole(AriaRole.Button, new() { Name = "End the break" }).ClickAsync();
        await clock.GetByRole(AriaRole.Button, new() { Name = "Clock out" }).ClickAsync();
        await Assertions.Expect(clock.GetByTestId("time-clock-state")).ToHaveTextAsync("Clocked out");
        await clock.GetByTestId("time-clock-today").Locator("summary").ClickAsync();
        await Assertions.Expect(clock.GetByTestId("time-clock-punch")).ToHaveCountAsync(4);

        // (3) Liam asks for next Thursday off; the director approves it and sees the gap.
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Lock", Exact = true }).ClickAsync();
        await tablet.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/tablet");
        await UnlockAsync(tablet, "Liam Fraser", "1357");
        var timeOff = tablet.GetByTestId("time-off");
        await timeOff.Locator("summary").ClickAsync();
        await timeOff.GetByLabel("First day off").FillAsync(Iso(thursday));
        await timeOff.GetByLabel("Last day off").FillAsync(Iso(thursday));
        await timeOff.GetByRole(AriaRole.Button, new() { Name = "Ask for time off" }).ClickAsync();
        await Assertions.Expect(timeOff.GetByTestId("time-off-message")).ToHaveTextAsync($"Asked for {PlannerRules.Day(thursday)}. The director will decide.");

        await office.ReloadAsync();
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var requests = office.GetByTestId("schedule-time-off-requests");
        await Assertions.Expect(requests.GetByTestId("schedule-request").Filter(new() { HasText = "Jordan Lee" }))
            .ToContainTextAsync($"Jordan Lee: {PlannerRules.Day(nextMonday.AddDays(4))}");
        await requests.GetByRole(AriaRole.Button, new() { Name = $"Approve Liam Fraser's time off, {PlannerRules.Day(thursday)}" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("schedule-status")).ToHaveTextAsync($"Approved Liam Fraser's time off: {PlannerRules.Day(thursday)}.");
        await Assertions.Expect(Cell(office, "Liam Fraser", thursday).GetByTestId("schedule-time-off")).ToHaveTextAsync("Time off");
        await Assertions.Expect(Cell(office, "Liam Fraser", thursday).GetByTestId("schedule-gap")).ToHaveTextAsync("Gap: on time off");
        await Assertions.Expect(requests.GetByTestId("schedule-gaps")).ToContainTextAsync($"Liam Fraser, {PlannerRules.Day(thursday)}");

        // (4) The last pay period's timesheets, from the demo punches, exported for payroll.
        await office.GetByTestId("schedule-timesheets-link").ClickAsync();
        await office.WaitForURLAsync(url => url.EndsWith("/app/schedule/timesheets"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var (from, to) = TimesheetRules.DefaultPeriod(today);
        await Assertions.Expect(office.GetByTestId("timesheets-heading")).ToHaveTextAsync($"{DemoData.CentreName}: {PlannerRules.Day(from)} to {PlannerRules.Day(to)}");
        ILocator Row(string name) => office.GetByTestId("timesheets-row").Filter(new() { HasText = name });
        // Grace: ten days of 6:58 AM to 3:02 PM, less 30 minutes; Liam: nine, his missed clock out not counted.
        await Assertions.Expect(Row("Grace Mensah").GetByTestId("timesheets-worked")).ToHaveTextAsync("75 h 40 min");
        await Assertions.Expect(Row("Grace Mensah").GetByTestId("timesheets-scheduled")).ToHaveTextAsync("75 h");
        await Assertions.Expect(Row("Liam Fraser").GetByTestId("timesheets-worked")).ToHaveTextAsync("72 h 36 min");
        await Assertions.Expect(Row("Liam Fraser").GetByTestId("timesheets-problems")).ToHaveTextAsync("1 problem");

        var download = await office.RunAndWaitForDownloadAsync(() => office.GetByTestId("timesheets-download").ClickAsync());
        var lines = (await File.ReadAllTextAsync(await download.PathAsync())).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Staff member,Day,Scheduled hours,Hours worked,First clock in,Last clock out,Unpaid break (minutes),Corrected,Notes", lines[0]);
        Assert.Contains($"Grace Mensah,{from:yyyy-MM-dd},7.50,7.57,6:58 AM,3:02 PM,30,No,", lines);
        Assert.Contains($"Liam Fraser,{from.AddDays(DemoData.MissedClockOutDay):yyyy-MM-dd},8.00,0.00,8:57 AM,,0,No,Clocked in at 8:57 AM with no clock out: not counted.", lines);

        // An educator has no Schedule.
        var educator = await SignedInAsync(EducatorEmail);
        await educator.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await Assertions.Expect(educator.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Schedule" })).ToHaveCountAsync(0);
    }

    [GeneratedRegex(@"^\d+ hours? this week breaks? a ratio with the shifts planned")]
    private static partial Regex BreakingHours();

    private static ILocator Cell(IPage page, string name, DateOnly day) =>
        page.GetByRole(AriaRole.Cell, new() { Name = $"{name}, {PlannerRules.Day(day)}", Exact = true });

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
        await page.GetByLabel("Tablet name").FillAsync("Scheduling checklist tablet");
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
