using System.Globalization;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.3, task 3: the 3.3 checklist in a real browser, with the demo data alone (no setting
/// up). (1) The demo director adds a staff member at the demo centre and records their RECE
/// registration and first aid, each with its expiry, and a vulnerable sector check, for which Alaga
/// works out when the next is due (s. 62(1)(a)); none is due within 30 days, so the home page doesn't
/// list them, though it lists Liam, whose demo first aid expires in 20 days. (2) With the demo clock
/// set 30 days before the first aid expires, the director's home page and Staff flag it. (3) The demo
/// educator can't open the staff member's page and has no alerts.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class StaffCredentialsChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private const string DirectorEmail = "director@demo.alaga.test";

    private const string EducatorEmail = "educator@demo.alaga.test";

    private const string Name = "Nadia Rahman";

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
    public async Task TheMilestone33Checklist_WithTheDemoDataAlone()
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            // (1) A new staff member, and their three credentials.
            await office.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await office.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Staff" }).ClickAsync();
            await office.WaitForURLAsync(url => url.EndsWith("/app/staff"));
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            await office.GetByLabel("Full name").FillAsync(Name);
            await office.GetByLabel("Kind of staff").SelectOptionAsync(new SelectOptionValue { Label = "Employee" });
            await office.GetByLabel("Qualification").SelectOptionAsync(new SelectOptionValue { Label = "Registered early childhood educator (RECE)" });
            await office.GetByLabel("College registration number").FillAsync("DEMO-10099");
            await office.GetByRole(AriaRole.Button, new() { Name = "Add staff member" }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("staff-status")).ToHaveTextAsync($"Saved {Name}.");
            // The demo data's one: due 20 days after the day it was added (today, unless this run began before midnight).
            await Assertions.Expect(Flags(office, "Liam Fraser")).ToContainTextAsync("First aid: due ");

            await office.GetByTestId("staff-name").Filter(new() { HasText = Name }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("staff-member-name")).ToHaveTextAsync(Name);
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            var address = new Uri(office.Url).AbsolutePath;
            var section = office.GetByTestId("staff-credentials");
            var form = section.GetByTestId("credential-form");

            var renewal = today.AddDays(335);
            await form.Locator("#credential-kind").SelectOptionAsync("EceRegistration");
            await form.GetByLabel("Registered or renewed on").FillAsync(Text(today.AddDays(-30)));
            await form.GetByLabel("Renewal due").FillAsync(Text(renewal));
            await form.GetByLabel("College registration number").FillAsync("DEMO-10099");
            await RecordAsync(section, "College of Early Childhood Educators registration");

            var expires = today.AddDays(60);
            await form.Locator("#credential-kind").SelectOptionAsync("FirstAid");
            await form.GetByLabel("Certified on").FillAsync(Text(today.AddYears(-2)));
            await form.GetByLabel("Expires on").FillAsync(Text(expires));
            await form.GetByLabel("Certificate number").FillAsync("FA-DEMO-2099");
            await RecordAsync(section, "Standard first aid with infant and child CPR");

            var checkedOn = today.AddDays(-14);
            await form.Locator("#credential-kind").SelectOptionAsync("VulnerableSectorCheck");
            await form.GetByLabel("Date of the check").FillAsync(Text(checkedOn));
            await RecordAsync(section, "Vulnerable sector check");

            ILocator State(string credential) => section.GetByRole(AriaRole.Listitem, new() { Name = credential, Exact = true }).GetByTestId("credential-state");
            await Assertions.Expect(State("Standard first aid with infant and child CPR")).ToHaveTextAsync($"Valid until {Day(expires)}.");
            await Assertions.Expect(State("Vulnerable sector check")).ToHaveTextAsync($"Dated {Day(checkedOn)}; a new check is due by {Day(checkedOn.AddYears(5))}.");
            await Assertions.Expect(State("College of Early Childhood Educators registration")).ToContainTextAsync(Day(renewal));
            await Assertions.Expect(section.GetByTestId("credential-history")).ToContainTextAsync("Everything recorded (3)");

            await office.GotoAsync(WebUrl("/app"));
            var alerts = office.GetByTestId("home-credential-alerts").GetByTestId("home-credential-alert");
            await Assertions.Expect(alerts.Filter(new() { HasText = "Liam Fraser" })).ToContainTextAsync($"Liam Fraser ({DemoData.CentreName}): First aid: due ");
            await Assertions.Expect(alerts.Filter(new() { HasText = Name })).ToHaveCountAsync(0);

            // (2) 30 days before the first aid expires, the director is told.
            office = await MoveClockAsync(office, expires.AddDays(-30), "09:00");
            alerts = office.GetByTestId("home-credential-alerts").GetByTestId("home-credential-alert");
            await Assertions.Expect(alerts.Filter(new() { HasText = Name })).ToHaveTextAsync(
                $"{Name} ({DemoData.CentreName}): First aid: due {Day(expires)}");
            await office.GotoAsync(WebUrl("/app/staff"));
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            await Assertions.Expect(Flags(office, Name)).ToHaveTextAsync($"First aid: due {Day(expires)}");

            // (3) The demo educator, of the same centre, can't see them.
            var educator = await SignedInAsync(EducatorEmail);
            await Assertions.Expect(educator.GetByTestId("display-name")).ToBeVisibleAsync();
            await Assertions.Expect(educator.GetByTestId("home-credential-alerts")).ToHaveCountAsync(0);
            await educator.GotoAsync(WebUrl(address));
            await Assertions.Expect(educator.GetByTestId("not-allowed")).ToHaveTextAsync("Not allowed");
            await Assertions.Expect(educator.GetByText("FA-DEMO-2099")).ToHaveCountAsync(0);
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

    private static ILocator Flags(IPage page, string name) =>
        page.GetByTestId("staff-row").Filter(new() { HasText = name }).GetByTestId("staff-credentials-cell");

    private static async Task RecordAsync(ILocator section, string credential)
    {
        await section.GetByTestId("credential-form").GetByRole(AriaRole.Button, new() { Name = "Record the credential" }).ClickAsync();
        await Assertions.Expect(section.GetByTestId("credential-status")).ToHaveTextAsync($"Recorded for {Name}: {credential}.");
    }

    private static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Day(DateOnly day) => day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    /// <summary>Moves the demo clock, then signs in again: weeks on, the earlier sign-in has expired.</summary>
    private async Task<IPage> MoveClockAsync(IPage office, DateOnly day, string time)
    {
        await office.GotoAsync(WebUrl("/app/demo-clock"));
        await office.GetByLabel("Date").FillAsync(Text(day));
        await office.GetByLabel("Time").FillAsync(time);
        await office.GetByRole(AriaRole.Button, new() { Name = "Set the clock" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("demo-clock-status").Or(office.GetByRole(AriaRole.Heading, new() { Name = "Sign in" }))).ToBeVisibleAsync();
        var again = await SignedInAsync(DirectorEmail);
        await Assertions.Expect(again.GetByTestId("demo-clock-banner")).ToContainTextAsync(Day(day));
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

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
