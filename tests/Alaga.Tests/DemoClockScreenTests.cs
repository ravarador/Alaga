using System.Globalization;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.2, task 8, in a real browser with the demo data alone: the 1.2 checklist's item
/// "Set the demo clock to 7:15 am in a program that opens at 7:00; the toddler room allows the
/// reduced two-thirds ratio, the infant room never does". The director moves the clock, a tablet
/// is unlocked with the demo PINs, and the demo centre's rooms show the reduced ratio rules.
/// The clock is the whole test site's, so the test always puts it back.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class DemoClockScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private const string DirectorEmail = "director@demo.alaga.test";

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
    public async Task At715_TheDemoToddlerRoomRunsAtTheReducedRatio_AndTheInfantRoomNever()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            await office.GotoAsync(WebUrl("/app/demo-clock"));
            await Assertions.Expect(office.GetByTestId("demo-clock-banner")).ToHaveCountAsync(0);

            // A day with no entries yet: two days from now, at 7:15 in the morning.
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(2);
            await office.GetByLabel("Date").FillAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await office.GetByLabel("Time").FillAsync("07:15");
            await office.GetByRole(AriaRole.Button, new() { Name = "Set the clock" }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("demo-clock-status")).ToHaveTextAsync("Clock set.");
            await Assertions.Expect(office.GetByTestId("demo-clock-shows")).ToHaveTextAsync(new Regex($"^{Regex.Escape(day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture))} at 7:1\\d AM E[SD]T$"));
            await Assertions.Expect(office.GetByTestId("demo-clock-moved")).ToContainTextAsync("by Demo Director");
            await Assertions.Expect(office.GetByTestId("demo-clock-banner")).ToContainTextAsync("Demo clock:");
            await Assertions.Expect(office.GetByTestId("demo-clock-banner").GetByRole(AriaRole.Link, new() { Name = "Change it" })).ToBeVisibleAsync();

            // A new tablet, unlocked with Liam's demo PIN: no PIN to set first.
            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Assertions.Expect(tablet.GetByTestId("demo-clock-banner")).ToContainTextAsync(new Regex(" at 7:1\\d AM "));

            // Busy Bees, toddlers, one educator: eight children are within the reduced ratio.
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Busy Bees" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("staff-in-room")).ToContainTextAsync("Liam Fraser");
            string[] toddlers = ["Maya Santos", "Leo Okafor", "Aria Chen", "Olivia Martin", "Kai Nakamura", "Sofia Rossi", "Amir Haddad", "Chloe Gagnon"];
            foreach (var name in toddlers)
            {
                await tablet.GetByRole(AriaRole.Button, new() { Name = $"Check in {name}" }).ClickAsync();
            }
            await Assertions.Expect(Tab(tablet, "Busy Bees").GetByTestId("room-count")).ToHaveTextAsync("8");
            await Assertions.Expect(tablet.GetByTestId("ratio-rule")).ToHaveTextAsync("Reduced toddler ratio 1:8 until 8:30 AM, groups of up to 15");
            await Assertions.Expect(tablet.GetByTestId("ratio-full")).ToBeVisibleAsync();
            await Assertions.Expect(tablet.GetByTestId("ratio-warning")).ToHaveCountAsync(0);

            // The ninth is over, even at the reduced ratio.
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Mateo Reyes" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("ratio-warning")).ToContainTextAsync(
                "Busy Bees needs 2 staff for 9 children, even at the reduced ratio of 1:8; 1 signed in.");

            // Amara unlocks with her demo PIN and signs in to Tiny Steps: four infants with one
            // educator are over at 7:15 too, because infants never run at a reduced ratio.
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Lock", Exact = true }).ClickAsync();
            await tablet.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/tablet");
            await UnlockAsync(tablet, "Amara Osei", "2468");
            await Tab(tablet, "Tiny Steps").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Tiny Steps" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("staff-in-room")).ToContainTextAsync("Amara Osei");
            foreach (var name in new[] { "Isla Campbell", "Arjun Patel", "Lily Nguyen", "Owen Kowalski" })
            {
                await tablet.GetByRole(AriaRole.Button, new() { Name = $"Check in {name}" }).ClickAsync();
            }
            await Assertions.Expect(Tab(tablet, "Tiny Steps").GetByTestId("room-count")).ToHaveTextAsync("4");
            await Assertions.Expect(tablet.GetByTestId("ratio-warning")).ToContainTextAsync("Tiny Steps needs 2 staff for 4 children; 1 signed in.");
            await Assertions.Expect(tablet.GetByTestId("ratio-note").Filter(new() { HasText = "An infant group never runs at a reduced ratio." })).ToBeVisibleAsync();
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
        await Assertions.Expect(office.GetByTestId("demo-clock-banner")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task ATabletUnlocks_WithTheClockPutBackAWholeDay_AndLocksAgain()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            await office.GotoAsync(WebUrl("/app/demo-clock"));
            var yesterday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(-1);
            await office.GetByLabel("Date").FillAsync(yesterday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await office.GetByLabel("Time").FillAsync("09:00");
            await office.GetByRole(AriaRole.Button, new() { Name = "Set the clock" }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("demo-clock-status")).ToHaveTextAsync("Clock set.");

            // Half a shift by the site's clock has long passed by the tablet's own. Playwright gives a cookie's
            // end as a float: for these years, one minute off either way.
            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            var session = Assert.Single(await tablet.Context.CookiesAsync(), c => c.Name == "Alaga.Tablet");
            Assert.InRange(DateTimeOffset.FromUnixTimeSeconds((long)session.Expires) - DateTimeOffset.UtcNow, TimeSpan.FromHours(11.9), TimeSpan.FromHours(12.1));

            await tablet.GetByRole(AriaRole.Button, new() { Name = "Lock", Exact = true }).ClickAsync();
            await tablet.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/tablet");
            Assert.DoesNotContain(await tablet.Context.CookiesAsync(), c => c.Name == "Alaga.Tablet");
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
    public async Task OnlyDirectorsAndOwners_CanOpenTheDemoClock()
    {
        var educator = await SignedInAsync("educator@demo.alaga.test");
        await educator.GotoAsync(WebUrl("/app/demo-clock"));
        await Assertions.Expect(educator.GetByRole(AriaRole.Heading, new() { Name = "Demo clock" })).ToHaveCountAsync(0);
        await Assertions.Expect(educator.GetByRole(AriaRole.Button, new() { Name = "Set the clock" })).ToHaveCountAsync(0);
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
        await page.GetByLabel("Tablet name").FillAsync("Demo clock tablet");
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
