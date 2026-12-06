using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.1, task 4: the Staff screen. A director adds staff with their qualification,
/// sees how many are qualified, and moves someone who left to former staff; another
/// organisation sees none of it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class StaffScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task Director_AddsQualifiedAndUnqualifiedStaff_AndMovesOneWhoLeftToFormerStaff()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Staffing");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "staffing-director", Role.Director, organisation.Id, organisation.CentreId);
        var page = await SignedInPageAsync(directorEmail);
        // Right after signing in, a click can land before the page is ready (as in PlannerScreenTests).
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Staff" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/app/staff"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("no-staff")).ToBeVisibleAsync();

        // A registered early childhood educator, with their College number.
        await page.GetByLabel("Full name").FillAsync("Grace Mensah");
        await page.GetByLabel("Kind of staff").SelectOptionAsync(new SelectOptionValue { Label = "Supervisor" });
        await page.GetByLabel("Qualification").SelectOptionAsync(new SelectOptionValue { Label = "Registered early childhood educator (RECE)" });
        await page.GetByLabel("College registration number").FillAsync("12345");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add staff member" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("staff-status")).ToHaveTextAsync("Saved Grace Mensah.");

        // An educator who isn't qualified, and a volunteer, who doesn't count toward ratios.
        await AddAsync(page, "Jordan Lee", "Employee", "Not qualified");
        await AddAsync(page, "Sam Rivera", "Student or volunteer (not an employee)", "Not qualified");

        await Assertions.Expect(page.GetByTestId("staff-summary")).ToHaveTextAsync("3 current staff, 1 qualified.");
        var grace = page.GetByTestId("staff-row").Filter(new() { HasText = "Grace Mensah" });
        await Assertions.Expect(grace.Locator("td")).ToHaveTextAsync([
            "Grace Mensah", "Supervisor", "Yes", "✓ Registered early childhood educator (RECE) · 12345",
            "RECE registration: missingFirst aid: missingVulnerable sector check: missing", "", "", "Change",
        ]);
        // Milestone 3.3, task 2: what she needs is flagged, one credential to a line.
        await Assertions.Expect(grace.GetByTestId("staff-credential-flag"))
            .ToHaveTextAsync(["RECE registration: missing", "First aid: missing", "Vulnerable sector check: missing"]);
        await Assertions.Expect(page.GetByTestId("staff-row").Filter(new() { HasText = "Sam Rivera" }).Locator("td").Nth(2)).ToHaveTextAsync("No");

        // Jordan left last week: they move to former staff and the counts follow.
        await page.GetByRole(AriaRole.Button, new() { Name = "Change Jordan Lee" }).ClickAsync();
        await Assertions.Expect(page.GetByLabel("Full name")).ToHaveValueAsync("Jordan Lee");
        await page.GetByLabel("Last day").FillAsync(DateTime.Today.AddDays(-7).ToString("yyyy-MM-dd"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Save changes" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("staff-status")).ToHaveTextAsync("Saved Jordan Lee.");
        await Assertions.Expect(page.GetByTestId("staff-summary")).ToHaveTextAsync("2 current staff, 1 qualified.");
        var former = page.GetByTestId("former-staff");
        await former.Locator("summary").ClickAsync();
        await Assertions.Expect(former.GetByTestId("staff-row")).ToHaveCountAsync(1);
        await Assertions.Expect(former.GetByTestId("staff-row")).ToContainTextAsync("Jordan Lee");

        // A last day before the first day is refused.
        await page.GetByRole(AriaRole.Button, new() { Name = "Change Grace Mensah" }).ClickAsync();
        await Assertions.Expect(page.GetByLabel("Full name")).ToHaveValueAsync("Grace Mensah");
        await page.GetByLabel("First day").FillAsync("2026-09-01");
        await page.GetByLabel("Last day").FillAsync("2026-08-01");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save changes" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("staff-error")).ToHaveTextAsync("The last day can't be before the first day.");

        // Each change is audited under the director's name and on their audit screen.
        var entries = await AuditLogAsync(organisation.Id);
        Assert.Equal(4, entries.Count);
        Assert.All(entries, e => Assert.Equal("Test staffing-director", e.ActorName));
        await OpenAsync(page, "/app/audit");
        await Assertions.Expect(page.GetByTestId("audit-log")).ToContainTextAsync("Added staff member Grace Mensah");
        await Assertions.Expect(page.GetByTestId("audit-log")).ToContainTextAsync("Changed staff member Jordan Lee");
    }

    [Fact]
    public async Task TheDemoCentresStaff_AreShown_ButNotToAnotherOrganisation()
    {
        var director = await SignedInPageAsync("director@demo.alaga.test");
        await OpenAsync(director, "/app/staff");
        await Assertions.Expect(director.GetByTestId("staff-summary")).ToHaveTextAsync("6 current staff, 3 qualified.");

        var maple = await SignedInPageAsync(DemoData.SecondOrganisationLogins[0].Email);
        await OpenAsync(maple, "/app/staff");
        await Assertions.Expect(maple.GetByRole(AriaRole.Heading, new() { Name = DemoData.SecondCentreName })).ToBeVisibleAsync();
        await Assertions.Expect(maple.Locator("main")).Not.ToContainTextAsync("Grace Mensah");
    }

    private static async Task AddAsync(IPage page, string name, string kind, string qualification)
    {
        await page.GetByLabel("Full name").FillAsync(name);
        await page.GetByLabel("Kind of staff").SelectOptionAsync(new SelectOptionValue { Label = kind });
        await page.GetByLabel("Qualification").SelectOptionAsync(new SelectOptionValue { Label = qualification });
        await page.GetByRole(AriaRole.Button, new() { Name = "Add staff member" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("staff-status")).ToHaveTextAsync($"Saved {name}.");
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

    private async Task<List<AuditEntry>> AuditLogAsync(Guid organisationId)
    {
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        return await db.AuditLog.AsNoTracking()
            .Where(e => e.OrganisationId == organisationId && e.EntityType == "StaffMember")
            .ToListAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
