using System.Globalization;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.1, task 2, in a real browser with the demo data: on the tablet, Liam logs an
/// observation of Maya and Aria with a new photo, the foundations it shows, and shared with their
/// families; the photo is in Maya's report; the office sees the observation on both children's
/// pages, with the photo. The demo clock puts the tablet on a day no other test uses; the clock is
/// the whole test site's, so the test puts it back.
/// </summary>
[Collection(AspireAppCollection.Name)]
public partial class TabletObservationScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static readonly string TurnedPhoto = Path.Combine(AppContext.BaseDirectory, "TestData", "phone-photo-turned.jpg");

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
    public async Task AnObservationFromTheTablet_WithANewPhoto_IsOnEachChildsPage()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            // Seventeen days from now is after every other test's day (the latest is 16).
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(17);
            office = await MoveClockAsync(office, day, "10:30");

            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Busy Bees" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("staff-in-room")).ToContainTextAsync("Liam Fraser");
            foreach (var name in new[] { "Maya Santos", "Aria Chen" })
            {
                await tablet.GetByRole(AriaRole.Button, new() { Name = $"Check in {name}" }).ClickAsync();
            }
            await Assertions.Expect(Tab(tablet, "Busy Bees").GetByTestId("room-count")).ToHaveTextAsync("2");

            foreach (var name in new[] { "Maya Santos", "Aria Chen" })
            {
                await tablet.GetByLabel($"Select {name}").CheckAsync();
            }
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Log an observation of selected" }).ClickAsync();
            var form = tablet.GetByTestId("tablet-observation-form");
            await Assertions.Expect(form.GetByTestId("tablet-observation-children")).ToContainTextAsync("Maya Santos");
            await Assertions.Expect(form.GetByTestId("tablet-observation-children")).ToContainTextAsync("Aria Chen");

            // Nothing written yet: the form says what is missing.
            await form.GetByRole(AriaRole.Button, new() { Name = "Log the observation" }).ClickAsync();
            await Assertions.Expect(form.GetByTestId("tablet-observation-problems")).ToContainTextAsync("Write what you saw.");

            await form.GetByLabel("What you saw").FillAsync("Built a ramp from blocks and took turns rolling cars down it.");
            await form.GetByLabel("Belonging").CheckAsync();
            await form.GetByLabel("Engagement").CheckAsync();
            await FileInputs.ChooseAsync(form.GetByLabel("Photo (optional): take or choose one"), TurnedPhoto);
            await Assertions.Expect(form.GetByTestId("tablet-observation-photo-chosen")).ToHaveTextAsync("phone-photo-turned.jpg");
            await form.GetByLabel("Share with the family").CheckAsync();
            await form.GetByRole(AriaRole.Button, new() { Name = "Log the observation" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync(LoggedMessage());
            await Assertions.Expect(tablet.GetByTestId("tablet-observation-form")).ToHaveCountAsync(0);

            // The photo is in Maya's report, with Aria.
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Maya Santos" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-photo-text")).ToHaveTextAsync("Photo (with Aria Chen)");

            // The office sees it on Maya's page and on Aria's, with the photo, shared.
            foreach (var (child, other) in new[] { (DemoData.Maya, "Aria Chen"), (DemoData.Aria, "Maya Santos") })
            {
                await office.GotoAsync(WebUrl($"/app/children/{child.Id}"));
                await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
                // The demo data has observations of Maya and Aria too: this one is found by its text.
                var observation = office.GetByTestId("child-observations").GetByTestId("observation")
                    .Filter(new() { HasText = "Built a ramp from blocks and took turns rolling cars down it." });
                await Assertions.Expect(observation).ToHaveCountAsync(1);
                await Assertions.Expect(observation.GetByTestId("observation-text")).ToHaveTextAsync("Built a ramp from blocks and took turns rolling cars down it.");
                await Assertions.Expect(observation.GetByTestId("observation-foundation")).ToHaveTextAsync(["Belonging", "Engagement"]);
                await Assertions.Expect(observation.GetByTestId("observation-shared")).ToHaveTextAsync("Shared with the family.");
                await Assertions.Expect(observation).ToContainTextAsync($"With {other}");
                await Assertions.Expect(observation).ToContainTextAsync("By Liam Fraser.");
                var image = observation.GetByTestId("observation-photo");
                await office.WaitForFunctionAsync("img => img.complete && img.naturalWidth > 0", await image.ElementHandleAsync());
            }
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

    /// <summary>The children are named in the room's order, which this test doesn't fix.</summary>
    [GeneratedRegex(@"^Observation logged for (Maya Santos, Aria Chen|Aria Chen, Maya Santos)\. Shared with the family\. The photo is in their report\.$")]
    private static partial Regex LoggedMessage();

    /// <summary>
    /// Moves the demo clock, then signs in again: seventeen days on, the sign-in made at the real
    /// time has expired, as in <c>MedicationDoseScreenTests</c>.
    /// </summary>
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
        await page.GetByLabel("Tablet name").FillAsync("Observation tablet");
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

    private static ILocator Row(IPage page, string child) => page.GetByTestId("child-row").Filter(new() { HasText = child });

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
