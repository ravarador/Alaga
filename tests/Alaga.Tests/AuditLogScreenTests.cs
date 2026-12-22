using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 0.3, task 6 and the milestone checklist's last line: every change shows in the audit
/// log with who made it and when. A director sees their own centres' changes; another
/// organisation sees none of them.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AuditLogScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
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
    public async Task RoomChanges_ShowWithWhoAndWhen_NewestFirst()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Logged");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "logged-director", Role.Director, organisation.Id, organisation.CentreId);
        var director = await SignedInPageAsync(directorEmail);
        await AddToddlerRoomAndRaiseItsCapacityAsync(director);

        await OpenAsync(director, "/app/audit");

        var lines = director.GetByTestId("audit-line");
        await Assertions.Expect(lines.Nth(0).Locator("td").Nth(1)).ToHaveTextAsync("Test logged-director");
        await Assertions.Expect(lines.Nth(0).Locator("td").Nth(2)).ToHaveTextAsync("Changed room Toddler 2Licensed capacity: 12 → 20");
        await Assertions.Expect(lines.Nth(1).Locator("td").Nth(2)).ToHaveTextAsync("Added room Toddler 2Age group: toddlerLicensed capacity: 12");
        // When: today's date in Ontario time, with the time zone.
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto"));
        await Assertions.Expect(lines.Nth(0).Locator("time")).ToContainTextAsync(today.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture));
        await Assertions.Expect(lines.Nth(0).Locator("time")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(" E[SD]T$"));
    }

    [Fact]
    public async Task ACalgaryCentresChanges_ShowInAlbertaTime()
    {
        // Alberta plan, task 1. The log shows each change in its centre's time zone as it is now.
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "CalgaryLog");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "calgary-director", Role.Director, organisation.Id, organisation.CentreId);
        var director = await SignedInPageAsync(directorEmail);
        await AddToddlerRoomAndRaiseItsCapacityAsync(director);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var centre = await db.Centres.SingleAsync(c => c.Id == organisation.CentreId);
            (centre.Province, centre.TimeZoneId) = (Provinces.Alberta, "America/Edmonton");
            await db.SaveChangesAsync();
        }

        await OpenAsync(director, "/app/audit");

        await Assertions.Expect(director.GetByText("Times are in the time zone of the centre each change is about.")).ToBeVisibleAsync();
        await Assertions.Expect(director.GetByTestId("audit-line").Nth(0).Locator("time")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(" ABT$"));
    }

    [Fact]
    public async Task Owner_SeesEveryCentre_DirectorOnlyTheirs_OtherOrganisationsNothing()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Scoped");
        var owner = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(owner, "/app/organisation");
        await owner.GetByLabel("Centre name").FillAsync("Scoped West");
        await owner.GetByRole(AriaRole.Button, new() { Name = "Add centre" }).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("setup-status")).ToHaveTextAsync("Added Scoped West.");

        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "scoped-director", Role.Director, organisation.Id, organisation.CentreId);
        var director = await SignedInPageAsync(directorEmail);
        await AddToddlerRoomAndRaiseItsCapacityAsync(director);

        await OpenAsync(owner, "/app/audit");
        var ownerLog = owner.GetByTestId("audit-log");
        await Assertions.Expect(ownerLog).ToContainTextAsync("Added centre Scoped West");
        await Assertions.Expect(ownerLog).ToContainTextAsync("Changed room Toddler 2");

        await OpenAsync(director, "/app/audit");
        var directorLog = director.GetByTestId("audit-log");
        await Assertions.Expect(directorLog).ToContainTextAsync("Changed room Toddler 2");
        await Assertions.Expect(directorLog).Not.ToContainTextAsync("Scoped West");

        var maple = await SignedInPageAsync(DemoData.SecondOrganisationLogins[0].Email);
        await OpenAsync(maple, "/app/audit");
        await Assertions.Expect(maple.Locator("main")).Not.ToContainTextAsync("Toddler 2");
        await Assertions.Expect(maple.Locator("main")).Not.ToContainTextAsync("Scoped");
    }

    [Fact]
    public async Task Educator_CantOpenTheAuditLog()
    {
        var page = await SignedInPageAsync("educator@demo.alaga.test");

        await page.GotoAsync(WebUrl("/app/audit"));

        await page.WaitForURLAsync(url => url.Contains("/app/not-allowed"));
    }

    private async Task AddToddlerRoomAndRaiseItsCapacityAsync(IPage page)
    {
        await OpenAsync(page, "/app/rooms");
        await page.GetByLabel("Room name").FillAsync("Toddler 2");
        await page.GetByLabel("Age group").SelectOptionAsync(new SelectOptionValue { Label = "Toddler" });
        await page.GetByLabel("Licensed capacity").FillAsync("12");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add room" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("room-status")).ToHaveTextAsync("Saved Toddler 2.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Change Toddler 2" }).ClickAsync();
        await Assertions.Expect(page.GetByLabel("Licensed capacity")).ToHaveValueAsync("12");
        await page.GetByLabel("Licensed capacity").FillAsync("20");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save changes" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("room-warning")).ToBeVisibleAsync();
    }

    private async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(WebUrl(path));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
    }

    private async Task<IPage> SignedInPageAsync(string email)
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
