using System.Globalization;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.6, task 4, in a real browser with the demo data. On a phone, the demo parent opens
/// Maya's page, goes to Medication and authorizes one: the form says what is missing, then takes
/// it. Maya's page lists it. The director finds it on Maya's office page and ends it; the parent
/// then sees it as ended; the audit log says both.
/// </summary>
/// <remarks>
/// It uses the real date, not the demo clock: the authorization starts today. Each run adds a
/// medication with its own name, so a second run on the same database finds its own.
/// </remarks>
[Collection(AspireAppCollection.Name)]
public class MedicationScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task AParentAuthorizesAMedicationOnTheirPhone_AndTheDirectorEndsIt()
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var medication = $"Amoxicillin 250 mg/5 mL ({Guid.NewGuid().ToString()[..6]})";

        var parent = await SignedInAsync(ParentEmail, playwright.Devices["iPhone 13"]);
        await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
        await parent.GetByTestId("family-medications-link").ClickAsync();
        await parent.WaitForURLAsync(url => url.EndsWith("/medications", StringComparison.Ordinal));
        await Assertions.Expect(parent.GetByRole(AriaRole.Heading, new() { Name = "Medication for Maya" })).ToBeVisibleAsync();

        var form = parent.GetByTestId("authorize-medication");
        await form.GetByLabel("Medication, as on the label").FillAsync(medication);
        await form.GetByLabel("How much each time").FillAsync("5 mL");
        await form.GetByRole(AriaRole.Button, new() { Name = "Authorize" }).ClickAsync();
        // What was typed stays; the form says what is missing.
        await Assertions.Expect(parent.GetByTestId("medication-problem")).ToHaveTextAsync("Give at least one time of day to give it.");
        await Assertions.Expect(form.GetByLabel("Medication, as on the label")).ToHaveValueAsync(medication);

        await form.GetByLabel("Time", new() { Exact = true }).FillAsync("09:00");
        await form.GetByLabel("Time 2 (optional)").FillAsync("13:30");
        await form.GetByLabel("First day").FillAsync(today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await form.GetByLabel("Last day").FillAsync(today.AddDays(6).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await form.GetByLabel("Instructions").FillAsync("With food");
        await form.GetByLabel("Type your full name to sign").FillAsync("Demo Parent");
        await form.GetByRole(AriaRole.Button, new() { Name = "Authorize" }).ClickAsync();
        await Assertions.Expect(parent.GetByTestId("medication-problem")).ToHaveTextAsync("Tick the box to say you authorize the centre to give it.");
        await form.GetByLabel("I authorize").CheckAsync();
        await form.GetByRole(AriaRole.Button, new() { Name = "Authorize" }).ClickAsync();
        await Assertions.Expect(parent.GetByTestId("medication-authorized-now")).ToContainTextAsync("Thank you.");

        var mine = parent.GetByTestId("family-medication").Filter(new() { HasText = medication });
        await Assertions.Expect(mine.GetByTestId("family-medication-state")).ToHaveTextAsync("Current");
        await Assertions.Expect(mine.GetByTestId("family-medication-schedule")).ToHaveTextAsync("5 mL at 9:00 AM and 1:30 PM");
        await Assertions.Expect(mine.GetByTestId("family-medication-dates")).ToHaveTextAsync(
            Alaga.Ratios.MedicationRules.DatesText(today, today.AddDays(6)));
        await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
        await Assertions.Expect(parent.GetByTestId("family-current-medication").Filter(new() { HasText = medication })).ToBeVisibleAsync();

        // The director finds it on Maya's office page, and ends it.
        var office = await SignedInAsync(DirectorEmail);
        await office.GotoAsync(WebUrl($"/app/children/{DemoData.Maya.Id}"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var row = office.GetByTestId("medication").Filter(new() { HasText = medication });
        await Assertions.Expect(row.GetByTestId("medication-schedule")).ToHaveTextAsync("5 mL at 9:00 AM and 1:30 PM");
        await Assertions.Expect(row.GetByTestId("medication-instructions")).ToHaveTextAsync("With food");
        await Assertions.Expect(row.GetByTestId("medication-authorized")).ToContainTextAsync("Authorized by Demo Parent (");
        await row.GetByRole(AriaRole.Button, new() { Name = $"End the authorization for {medication}" }).ClickAsync();
        await row.GetByRole(AriaRole.Button, new() { Name = "Yes, end it" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("medication-status")).ToHaveTextAsync("The authorization is ended. Staff will give no more of it.");
        await Assertions.Expect(row.GetByTestId("medication-state")).ToHaveTextAsync("Ended");
        await Assertions.Expect(row.GetByTestId("medication-authorized")).ToContainTextAsync("Ended by ");
        await Assertions.Expect(row.GetByRole(AriaRole.Button, new() { Name = $"End the authorization for {medication}" })).ToHaveCountAsync(0);

        // The parent sees it ended, and no longer among Maya's current medication.
        await parent.GotoAsync(WebUrl(Alaga.Web.Medications.MedicationService.FamilyMedicationsPath(DemoData.Maya.Id)));
        await Assertions.Expect(mine.GetByTestId("family-medication-state")).ToHaveTextAsync("Ended");
        await Assertions.Expect(mine.GetByTestId("family-medication-ended")).ToContainTextAsync("By ");
        await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
        await Assertions.Expect(parent.GetByTestId("family-current-medication").Filter(new() { HasText = medication })).ToHaveCountAsync(0);

        await office.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(office.GetByText($"Medication authorized: Maya Santos, {medication}")).ToBeVisibleAsync();
        await Assertions.Expect(office.GetByText($"Medication authorization ended: Maya Santos, {medication}")).ToBeVisibleAsync();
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

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
