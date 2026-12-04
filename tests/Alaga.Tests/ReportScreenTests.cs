using System.Globalization;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.3, task 2, in a real browser with the demo data: the 1.3 checklist's item "Log a nap
/// for 5 children at once, then edit one child's wake time". The demo clock puts the tablet on a
/// day with no entries, at lunchtime; the director then moves it on to the afternoon, when one
/// child wakes. The clock is the whole test site's, so the test always puts it back.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ReportScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private const string DirectorEmail = "director@demo.alaga.test";

    private static readonly string[] Napping = ["Maya Santos", "Leo Okafor", "Aria Chen", "Olivia Martin", "Kai Nakamura"];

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

    [Fact]
    public async Task ANapForFiveChildrenAtOnce_ThenOneChildsWakeTime()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            // A day no other test uses: three days from now, at 12:30.
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(3);
            await SetClockAsync(office, day, "12:30");

            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Busy Bees" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("staff-in-room")).ToContainTextAsync("Liam Fraser");
            // A report opens at check-in: none before.
            await Assertions.Expect(tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Maya Santos" })).ToHaveCountAsync(0);
            foreach (var name in Napping)
            {
                await tablet.GetByRole(AriaRole.Button, new() { Name = $"Check in {name}" }).ClickAsync();
            }
            await Assertions.Expect(Tab(tablet, "Busy Bees").GetByTestId("room-count")).ToHaveTextAsync("5");

            // The nap, for all five at once.
            foreach (var name in Napping)
            {
                await tablet.GetByLabel($"Select {name}").CheckAsync();
            }
            await Assertions.Expect(tablet.GetByTestId("selected-count")).ToHaveTextAsync("5 selected");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Add to the report of selected" }).ClickAsync();
            await tablet.GetByLabel("What", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Nap" });
            await tablet.GetByLabel("Fell asleep").FillAsync("12:15");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Save for 5 children" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Added to the report (nap): 5 children.");
            await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);
            await Assertions.Expect(tablet.GetByTestId("not-saved")).ToHaveCountAsync(0);

            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Maya Santos" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-text")).ToHaveTextAsync("Asleep since 12:15 PM.");
            await Assertions.Expect(tablet.GetByTestId("report").GetByText("by Liam Fraser")).ToBeVisibleAsync();

            // Two hours on, Maya wakes at 2:00. The tablet reads the same clock.
            await SetClockAsync(office, day, "14:30");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Change the nap at 12:15 PM" }).ClickAsync();
            await Assertions.Expect(tablet.GetByLabel("Fell asleep")).ToHaveValueAsync("12:15");
            await tablet.GetByLabel("Woke").FillAsync("14:00");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Save the change" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-text")).ToHaveTextAsync("Napped 12:15 PM to 2:00 PM (1 h 45 min).");
            await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);

            // Stored: after a reload Maya's nap has its wake time, and the others are still asleep.
            await tablet.ReloadAsync();
            await Assertions.Expect(tablet.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Maya Santos" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-text")).ToHaveTextAsync("Napped 12:15 PM to 2:00 PM (1 h 45 min).");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Close the report" }).ClickAsync();
            foreach (var name in Napping.Skip(1))
            {
                await tablet.GetByRole(AriaRole.Button, new() { Name = $"Report for {name}" }).ClickAsync();
                await Assertions.Expect(tablet.GetByTestId("report-text")).ToHaveTextAsync("Asleep since 12:15 PM.");
                await tablet.GetByRole(AriaRole.Button, new() { Name = "Close the report" }).ClickAsync();
            }

            // The change is in the audit log, under Liam on the tablet.
            await office.GotoAsync(WebUrl("/app/audit"));
            await Assertions.Expect(office.GetByText("Daily report: Maya Santos, nap corrected").First).ToBeVisibleAsync();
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

    private async Task SetClockAsync(IPage office, DateOnly day, string time)
    {
        await office.GotoAsync(WebUrl("/app/demo-clock"));
        await office.GetByLabel("Date").FillAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await office.GetByLabel("Time").FillAsync(time);
        await office.GetByRole(AriaRole.Button, new() { Name = "Set the clock" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("demo-clock-status")).ToHaveTextAsync("Clock set.");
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
        await page.GetByLabel("Tablet name").FillAsync("Daily report tablet");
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
