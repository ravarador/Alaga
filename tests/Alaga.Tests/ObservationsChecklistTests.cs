using System.Globalization;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.1, task 5: the 3.1 checklist in a real browser, with the demo data alone (no setting
/// up). (1) On the tablet, Liam logs an observation of Zara with a new photo, tagged to engagement,
/// and the office sees it on her page with the photo. (2) Maya's portfolio shows her observations
/// month by month; on their phone the demo parent sees the three shared ones and not the one that
/// isn't. (3) Busy Bees' evidence report shows each foundation's count this month and names Kai,
/// Sofia, Amir and Mateo, who have none. Items 2 and 3 run at the real time, as the demo data's
/// days are counted from it; item 1 moves the demo clock to a day no other test uses, and puts it back.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ObservationsChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static readonly string TurnedPhoto = Path.Combine(AppContext.BaseDirectory, "TestData", "phone-photo-turned.jpg");

    private const string DirectorEmail = "director@demo.alaga.test";

    private const string ParentEmail = "parent@demo.alaga.test";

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
    public async Task TheMilestone31Checklist_WithTheDemoDataAlone()
    {
        var office = await SignedInAsync(DirectorEmail);

        // (2) Maya's portfolio. On the office page, month by month, the demo observations, shared or not.
        await office.GotoAsync(WebUrl($"/app/children/{DemoData.Maya.Id}"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var section = office.GetByTestId("child-observations");
        var mayas = DemoData.Observations.Where(o => o.Children.Contains(DemoData.Maya)).ToList();
        foreach (var demo in mayas)
        {
            var row = section.GetByTestId("observation").Filter(new() { HasText = demo.Text });
            await Assertions.Expect(row.GetByTestId("observation-shared"))
                .ToHaveTextAsync(demo.SharedWithFamily ? "Shared with the family." : "Not shared with the family.");
        }
        Assert.True(await section.GetByTestId("portfolio-month").CountAsync() >= 2, "Maya's observations span at least two months.");
        await Assertions.Expect(section.GetByTestId("portfolio-summary")).ToContainTextAsync("observations: Belonging");

        // On the parent's phone: the shared ones, and not the other.
        var parent = await SignedInAsync(ParentEmail, playwright.Devices["iPhone 13"]);
        await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
        await parent.GetByTestId("family-portfolio-link").ClickAsync();
        await Assertions.Expect(parent.GetByTestId("family-portfolio-heading")).ToHaveTextAsync("Maya's portfolio");
        foreach (var demo in mayas)
        {
            await Assertions.Expect(parent.GetByTestId("family-observation-text").Filter(new() { HasText = demo.Text }))
                .ToHaveCountAsync(demo.SharedWithFamily ? 1 : 0);
        }
        Assert.Equal(3, mayas.Count(o => o.SharedWithFamily));

        // (3) Busy Bees' evidence report for this month: each foundation's count, and the children with none.
        await office.GotoAsync(WebUrl("/app/observations"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await office.Locator("#evidence-room").SelectOptionAsync(new SelectOptionValue { Label = $"{DemoData.CentreName} · Busy Bees" });
        var report = office.GetByTestId("evidence-report");
        var thisMonth = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        await Assertions.Expect(report.GetByTestId("evidence-heading")).ToHaveTextAsync($"Busy Bees, {thisMonth.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}");
        await Assertions.Expect(report.GetByTestId("evidence-foundation")).ToHaveCountAsync(4);
        foreach (var name in new[] { "Belonging", "Well-being", "Engagement", "Expression" })
        {
            await Assertions.Expect(report.GetByTestId("evidence-foundation").Filter(new() { HasText = name })).ToHaveCountAsync(1);
        }
        foreach (var child in new[] { DemoData.Kai, DemoData.Sofia, DemoData.Amir, DemoData.Mateo })
        {
            await Assertions.Expect(report.GetByTestId("evidence-with-none")).ToContainTextAsync($"{child.FirstName} {child.LastName}");
        }

        try
        {
            // (1) An observation with a photo, from the tablet, on a day no other test uses (the latest is 17).
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(18);
            office = await MoveClockAsync(office, day, "10:00");
            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Little Explorers").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Little Explorers" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Zara Ahmed" }).ClickAsync();
            await tablet.GetByLabel("Select Zara Ahmed").CheckAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Log an observation of selected" }).ClickAsync();
            var form = tablet.GetByTestId("tablet-observation-form");
            await form.GetByLabel("What you saw").FillAsync("Counted the steps to the slide: one to ten, then back down.");
            await form.GetByLabel("Engagement").CheckAsync();
            await FileInputs.ChooseAsync(form.GetByLabel("Photo (optional): take or choose one"), TurnedPhoto);
            await Assertions.Expect(form.GetByTestId("tablet-observation-photo-chosen")).ToHaveTextAsync("phone-photo-turned.jpg");
            await form.GetByRole(AriaRole.Button, new() { Name = "Log the observation" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Observation logged for Zara Ahmed. The photo is in their report.");

            await office.GotoAsync(WebUrl($"/app/children/{DemoData.Zara.Id}"));
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            var zaras = office.GetByTestId("child-observations").GetByTestId("observation").Filter(new() { HasText = "Counted the steps to the slide" });
            await Assertions.Expect(zaras.GetByTestId("observation-foundation")).ToHaveTextAsync("Engagement");
            await office.WaitForFunctionAsync("img => img.complete && img.naturalWidth > 0", await zaras.GetByTestId("observation-photo").ElementHandleAsync());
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

    /// <summary>
    /// Moves the demo clock, then signs in again: eighteen days on, the sign-in made at the real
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

    private async Task<IPage> SignedInAsync(string email, BrowserNewContextOptions? device = null)
    {
        var options = device ?? new BrowserNewContextOptions();
        options.IgnoreHTTPSErrors = true;
        var context = await browser.NewContextAsync(options);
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
        await page.GetByLabel("Tablet name").FillAsync("Checklist 3.1 tablet");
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
