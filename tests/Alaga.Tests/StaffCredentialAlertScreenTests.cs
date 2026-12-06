using System.Globalization;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.3, task 2, in a real browser, in an organisation of its own: Grace's first aid
/// expires in 10 days, Jordan has nothing on file, and Priya is up to date. The director's home page
/// lists Jordan and Grace to follow up, with links; Staff counts two and flags each row. An educator's
/// home page has no such list.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class StaffCredentialAlertScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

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
    public async Task TheDirector_IsAlertedOnTheHomePage_AndTheStaffList()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "CredentialAlerts");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var expires = today.AddDays(10);
        var graceId = Guid.NewGuid();
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var now = DateTimeOffset.UtcNow;
            StaffMember Member(Guid id, string name) => new()
            {
                Id = id, OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = name, Kind = StaffKind.Employee,
                StartDate = new DateOnly(2024, 1, 8), CreatedAtUtc = now,
            };
            var priya = Member(Guid.NewGuid(), "Priya Patel");
            db.Staff.AddRange(Member(graceId, "Grace Mensah"), Member(Guid.NewGuid(), "Jordan Lee"), priya);
            StaffCredential Credential(Guid staffId, StaffCredentialKind kind, DateOnly issued, DateOnly? until = null) => new()
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, StaffMemberId = staffId, Kind = kind, IssuedOn = issued, ExpiresOn = until,
                RecordedAtUtc = now, RecordedByName = "Test",
            };
            db.StaffCredentials.AddRange(
                Credential(graceId, StaffCredentialKind.FirstAid, today.AddYears(-3), expires),
                Credential(graceId, StaffCredentialKind.VulnerableSectorCheck, today.AddDays(-60)),
                Credential(priya.Id, StaffCredentialKind.FirstAid, today.AddYears(-1), today.AddYears(2)),
                Credential(priya.Id, StaffCredentialKind.VulnerableSectorCheck, today.AddDays(-60)));
            await db.SaveChangesAsync();
        }
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "alerts-director", Role.Director, organisation.Id, organisation.CentreId);
        var educatorEmail = await TestAccounts.CreateAccountAsync(fixture, "alerts-educator", Role.Educator, organisation.Id, organisation.CentreId);

        var page = await SignedInAsync(directorEmail);
        var home = page.GetByTestId("home-credential-alerts");
        await Assertions.Expect(home.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Staff credentials to follow up");
        await Assertions.Expect(home.GetByTestId("home-credential-alert")).ToHaveTextAsync([
            $"Jordan Lee ({organisation.CentreName}): First aid: missing; Vulnerable sector check: missing",
            $"Grace Mensah ({organisation.CentreName}): First aid: due {expires.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)}",
        ]);
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await home.GetByRole(AriaRole.Link, new() { Name = "Grace Mensah" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("staff-member-name")).ToHaveTextAsync("Grace Mensah");

        await page.GotoAsync(WebUrl("/app/staff"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("credential-summary")).ToHaveTextAsync("2 staff members have a credential missing, overdue or due within 30 days.");
        ILocator Flags(string name) => page.GetByTestId("staff-row").Filter(new() { HasText = name }).GetByTestId("staff-credentials-cell");
        await Assertions.Expect(Flags("Jordan Lee").GetByTestId("staff-credential-flag")).ToHaveTextAsync(["First aid: missing", "Vulnerable sector check: missing"]);
        await Assertions.Expect(Flags("Grace Mensah")).ToHaveTextAsync($"First aid: due {expires.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)}");
        await Assertions.Expect(Flags("Priya Patel")).ToHaveTextAsync("Up to date");

        var educator = await SignedInAsync(educatorEmail);
        await Assertions.Expect(educator.GetByTestId("display-name")).ToBeVisibleAsync();
        await Assertions.Expect(educator.GetByTestId("home-credential-alerts")).ToHaveCountAsync(0);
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
