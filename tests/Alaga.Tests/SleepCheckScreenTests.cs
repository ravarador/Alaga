using System.Globalization;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.6, task 3, in a real browser with the demo data. The director sets the infant room
/// Tiny Steps to check each sleeping child every 15 minutes, from the centre's own sleep policy.
/// On the tablet, Isla falls asleep; when her first check is overdue her row says so, and the
/// educator records the check with how she lay, which moves the next one on 15 minutes. The check
/// is in her report on the tablet and in the audit log. QA BUG-008: the check has no "Remove"; the
/// educator corrects how she lay, with a reason, which the audit log shows.
/// </summary>
/// <remarks>
/// The demo clock is set four days ahead, the menu and incident-signing tests' day: none of the
/// other tests on it checks a child into Tiny Steps. The room's interval is the demo data's, so the
/// test puts it back to none, and the clock back to the real time, whatever happens.
/// </remarks>
[Collection(AspireAppCollection.Name)]
public class SleepCheckScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string DirectorEmail = "director@demo.alaga.test";
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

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
    public async Task AnOverdueSleepCheck_ShowsOnTheTablet_AndTheCheckIsRecordedWithHowTheChildLay()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            await SetTinyStepsSleepChecksAsync(office, "15");
            var row = office.GetByTestId("room").Filter(new() { HasText = "Tiny Steps" });
            await Assertions.Expect(row.GetByTestId("room-sleep-checks")).ToHaveTextAsync("Every 15 minutes");

            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(4);
            await SetClockAsync(office, day, "13:00");

            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Tiny Steps").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Isla Campbell" }).ClickAsync();
            await Assertions.Expect(tablet.GetByRole(AriaRole.Button, new() { Name = "Check out Isla Campbell" })).ToBeVisibleAsync();
            // Awake: no check is due.
            await Assertions.Expect(tablet.GetByTestId("sleep-check-due")).ToHaveCountAsync(0);

            // Isla fell asleep at 12:40: her first check was due at 12:55, so at 1:00 it is late.
            await tablet.GetByLabel("Select Isla Campbell").CheckAsync();
            await Assertions.Expect(tablet.GetByTestId("selected-count")).ToHaveTextAsync("1 selected");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Add to the report of selected" }).ClickAsync();
            await tablet.GetByLabel("What", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Nap" });
            await tablet.GetByLabel("Fell asleep").FillAsync("12:40");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            var due = tablet.GetByTestId("sleep-check-due");
            await Assertions.Expect(due).ToHaveTextAsync("Sleep check late: was due at 12:55 PM");
            await Assertions.Expect(tablet.GetByRole(AriaRole.Alert).Filter(new() { HasText = "Sleep check late" })).ToBeVisibleAsync();

            // In an infant room the check says how the child lay.
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sleep check for Isla Campbell" }).ClickAsync();
            await Assertions.Expect(tablet.GetByRole(AriaRole.Group, new() { Name = "How is Isla Campbell lying?" })).ToBeVisibleAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Isla Campbell is on their back" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Sleep check saved for Isla Campbell: on their back.");
            await Assertions.Expect(due).ToHaveTextAsync("Sleep check due at 1:15 PM");
            await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);
            await Assertions.Expect(tablet.GetByTestId("not-saved")).ToHaveCountAsync(0);

            // Stored: after a reload the check is in Isla's report and the next one is still 1:15.
            await tablet.ReloadAsync();
            await Assertions.Expect(tablet.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            await Tab(tablet, "Tiny Steps").ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("sleep-check-due")).ToHaveTextAsync("Sleep check due at 1:15 PM");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Isla Campbell" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-text")).ToHaveTextAsync(["Asleep since 12:40 PM.", "Sleep check: on their back."]);

            // QA BUG-008: a sleep check has no "Remove"; it is corrected the same day, with a reason.
            var check = tablet.GetByTestId("report-entry").Filter(new() { HasText = "Sleep check:" });
            await Assertions.Expect(check.GetByRole(AriaRole.Button, new() { Name = "Remove" })).ToHaveCountAsync(0);
            await check.GetByRole(AriaRole.Button, new() { Name = "Correct the sleep check at" }).ClickAsync();
            var correction = check.GetByTestId("sleep-check-correction");
            await correction.GetByRole(AriaRole.Button, new() { Name = "Lying on their side" }).ClickAsync();
            await Assertions.Expect(correction.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Say why the sleep check is corrected.");
            await correction.GetByLabel("Why it is corrected").FillAsync("She was on her side; I pressed back by mistake");
            await correction.GetByRole(AriaRole.Button, new() { Name = "Lying on their side" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-text")).ToHaveTextAsync(["Asleep since 12:40 PM.", "Sleep check: on their side."]);
            await Assertions.Expect(tablet.GetByTestId("sleep-check-corrected")).ToHaveTextAsync("Corrected: She was on her side; I pressed back by mistake");
            await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);
            await Assertions.Expect(tablet.GetByTestId("not-saved")).ToHaveCountAsync(0);
            // The correction keeps the check's time, so the next one is still due at 1:15.
            await Assertions.Expect(tablet.GetByTestId("sleep-check-due")).ToHaveTextAsync("Sleep check due at 1:15 PM");

            // Twenty minutes on with no check, it is late again, by itself.
            await SetClockAsync(office, day, "13:20");
            await Assertions.Expect(tablet.GetByTestId("sleep-check-due")).ToHaveTextAsync("Sleep check late: was due at 1:15 PM", new() { Timeout = 30_000 });

            await office.GotoAsync(WebUrl("/app/audit"));
            await Assertions.Expect(office.GetByText("Daily report: Isla Campbell, sleep check").First).ToBeVisibleAsync();
            await Assertions.Expect(office.GetByText("Daily report: Isla Campbell, sleep check corrected").First).ToBeVisibleAsync();
            await Assertions.Expect(office.GetByText("Reason: She was on her side; I pressed back by mistake").First).ToBeVisibleAsync();
            await Assertions.Expect(office.GetByText("Changed room Tiny Steps").First).ToBeVisibleAsync();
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
            await SetTinyStepsSleepChecksAsync(office, "");
        }
    }

    private async Task SetTinyStepsSleepChecksAsync(IPage office, string minutes)
    {
        await office.GotoAsync(WebUrl("/app/rooms"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await office.GetByRole(AriaRole.Button, new() { Name = "Change Tiny Steps" }).ClickAsync();
        // Wait for the form to hold the room, or the render that fills it would overwrite the minutes.
        await Assertions.Expect(office.GetByLabel("Room name")).ToHaveValueAsync("Tiny Steps");
        await Assertions.Expect(office.GetByTestId("room-sleep-checks-hint")).ToContainTextAsync("(O. Reg. 137/15, s. 33.1)");
        await office.GetByLabel("Check each sleeping child every").FillAsync(minutes);
        await office.GetByRole(AriaRole.Button, new() { Name = "Save changes" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("room-status")).ToContainTextAsync("Saved Tiny Steps");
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
        await page.GetByLabel("Tablet name").FillAsync("Sleep checks tablet");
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
