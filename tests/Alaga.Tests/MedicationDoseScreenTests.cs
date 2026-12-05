using System.Globalization;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.6, task 5, in a real browser with the demo data. The demo parent authorizes a
/// medication for Maya on their phone. On the tablet, Liam checks Maya and Leo in: Leo has no
/// authorization, so his medication form says none can be given and has nothing to save. Liam
/// records Maya's dose against her authorization; the form then lists it. The parent sees the dose
/// on Maya's medication page and her page, the director on Maya's office page, and the audit log
/// says "Medication given".
/// </summary>
/// <remarks>
/// The demo clock is set 16 days ahead, at 10:00; the dose is given at 9:05. Days 1 to 13 are
/// other tests' (the daily reports checklist takes the first weekday a week or more away, often
/// day 7), and day 15 is the 1.6 checklist's. A sign-in made at the real time runs out that far
/// ahead, so the director signs in again once the clock moves, and again once it is back. The authorization runs from that day for a week and has its own name each run. The clock
/// goes back to the real time whatever happens.
/// </remarks>
[Collection(AspireAppCollection.Name)]
public class MedicationDoseScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string DirectorEmail = "director@demo.alaga.test";
    private const string ParentEmail = "parent@demo.alaga.test";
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
    public async Task ADoseIsGivenOnTheTablet_OnlyAgainstAnAuthorization_AndTheFamilyAndOfficeSeeIt()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(16);
            office = await MoveClockAsync(office, day, "10:00");
            var medication = $"Amoxicillin 250 mg/5 mL ({Guid.NewGuid().ToString()[..6]})";
            var doseText = $"{day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture)} at 9:05 AM, by Liam Fraser: With breakfast";

            // The parent authorizes it on their phone, for a week from that day.
            var parent = await SignedInAsync(ParentEmail, playwright.Devices["iPhone 13"]);
            await parent.GotoAsync(WebUrl(Alaga.Web.Medications.MedicationService.FamilyMedicationsPath(DemoData.Maya.Id)));
            var form = parent.GetByTestId("authorize-medication");
            await form.GetByLabel("Medication, as on the label").FillAsync(medication);
            await form.GetByLabel("How much each time").FillAsync("5 mL");
            await form.GetByLabel("Time", new() { Exact = true }).FillAsync("09:00");
            await form.GetByLabel("First day").FillAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await form.GetByLabel("Last day").FillAsync(day.AddDays(6).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await form.GetByLabel("Type your full name to sign").FillAsync("Demo Parent");
            await form.GetByLabel("I authorize").CheckAsync();
            await form.GetByRole(AriaRole.Button, new() { Name = "Authorize" }).ClickAsync();
            await Assertions.Expect(parent.GetByTestId("medication-authorized-now")).ToContainTextAsync("Thank you.");
            var mine = parent.GetByTestId("family-medication").Filter(new() { HasText = medication });
            await Assertions.Expect(mine.GetByTestId("family-no-doses")).ToHaveTextAsync("Not given yet.");

            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Maya Santos" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Leo Okafor" }).ClickAsync();

            // Leo has no authorization: nothing can be given.
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Medication for Leo Okafor" }).ClickAsync();
            var leo = tablet.GetByTestId("medication-form");
            await Assertions.Expect(leo.GetByTestId("no-medication")).ToHaveTextAsync(
                "No medication is authorized for Leo Okafor today, so none can be given. A guardian authorizes medication on the family pages.");
            await Assertions.Expect(leo.GetByRole(AriaRole.Button, new() { Name = "Record the dose" })).ToHaveCountAsync(0);
            await leo.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("medication-form")).ToHaveCountAsync(0);

            // Maya's dose, against her authorization.
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Medication for Maya Santos" }).ClickAsync();
            var maya = tablet.GetByTestId("medication-form");
            await maya.GetByLabel(medication).CheckAsync();
            await maya.GetByLabel("Given at").FillAsync("09:05");
            await maya.GetByLabel("Note (optional)").FillAsync("With breakfast");
            await maya.GetByRole(AriaRole.Button, new() { Name = "Record the dose" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync(
                $"Dose saved for Maya Santos: {medication}, 5 mL at 9:05 AM.");
            await Assertions.Expect(tablet.GetByTestId("medication-form")).ToHaveCountAsync(0);

            // Stored: after a reload the form lists it.
            await tablet.ReloadAsync();
            await Assertions.Expect(tablet.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Medication for Maya Santos" }).ClickAsync();
            var given = tablet.GetByTestId("medication-authorization").Filter(new() { HasText = medication });
            await Assertions.Expect(given.GetByTestId("dose-today")).ToHaveTextAsync("Given at 9:05 AM by Liam Fraser: With breakfast");

            // The family sees it on the medication page and on Maya's page.
            await parent.ReloadAsync();
            await Assertions.Expect(mine.GetByTestId("family-dose")).ToHaveTextAsync(doseText);
            await Assertions.Expect(mine.GetByTestId("family-no-doses")).ToHaveCountAsync(0);
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            await Assertions.Expect(parent.GetByTestId("family-current-medication").Filter(new() { HasText = medication }))
                .ToContainTextAsync($"Last given {day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture)} at 9:05 AM, by Liam Fraser");

            // The office sees it on Maya's page.
            await office.GotoAsync(WebUrl($"/app/children/{DemoData.Maya.Id}"));
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            var row = office.GetByTestId("medication").Filter(new() { HasText = medication });
            var doses = row.GetByTestId("medication-doses");
            await Assertions.Expect(doses).ToContainTextAsync("Given once");
            await doses.Locator("summary").ClickAsync();
            await Assertions.Expect(row.GetByTestId("medication-dose")).ToHaveTextAsync(doseText);

            await office.GotoAsync(WebUrl("/app/audit"));
            await Assertions.Expect(office.GetByText($"Medication given: Maya Santos, {medication}")).ToBeVisibleAsync();
        }
        finally
        {
            // A sign-in made on one side of a two-week move of the clock doesn't hold on the other:
            // sign in afresh on each side.
            office = await SignedInAsync(DirectorEmail);
            await office.GotoAsync(WebUrl("/app/demo-clock"));
            var reset = office.GetByRole(AriaRole.Button, new() { Name = "Back to the real time" });
            if (await reset.CountAsync() > 0)
            {
                await reset.ClickAsync();
            }
            office = await SignedInAsync(DirectorEmail);
            await office.GotoAsync(WebUrl("/app/demo-clock"));
            await Assertions.Expect(office.GetByRole(AriaRole.Button, new() { Name = "Back to the real time" })).ToHaveCountAsync(0);
            await Assertions.Expect(office.GetByTestId("demo-clock-banner")).ToHaveCountAsync(0);
        }
    }

    /// <summary>
    /// Moves the demo clock two weeks or more ahead. A sign-in made at the real time runs out by the
    /// app's clock (seen in this test, 15 days ahead), so the page may show the sign-in form
    /// instead of "Clock set.": the director signs in again, and the banner shows the new day.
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
        await page.GetByLabel("Tablet name").FillAsync("Medication tablet");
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
