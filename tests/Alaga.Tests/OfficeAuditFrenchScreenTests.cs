using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.4, task 5c, in a real browser: an owner whose account says French renames a centre
/// and reads the change in the audit log in French, with the time in French, while an English
/// colleague reads the same entry in English.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OfficeAuditFrenchScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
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
    public async Task AnOwnerInFrench_ReadsTheAuditLogInFrench()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, $"Journal{suffix}");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.Users.SingleAsync(u => u.Email == organisation.OwnerEmail)).Language = "fr";
            await db.SaveChangesAsync();
        }

        var owner = await SignedInAsync(organisation.OwnerEmail);
        await OpenAsync(owner, "/app/organisation");
        await owner.GetByRole(AriaRole.Button, new() { Name = $"Renommer {organisation.CentreName}" }).ClickAsync();
        await owner.GetByLabel($"Nouveau nom pour {organisation.CentreName}").FillAsync($"Est {suffix}");
        await owner.GetByRole(AriaRole.Button, new() { Name = "Enregistrer", Exact = true }).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("setup-status")).ToHaveTextAsync($"Le centre a été renommé Est {suffix}.");

        await OpenAsync(owner, "/app/audit");
        await Assertions.Expect(owner.Locator("h1")).ToHaveTextAsync("Journal d'audit");
        var line = owner.GetByTestId("audit-line").Filter(new() { HasText = $"Modification : centre Est {suffix}" });
        await Assertions.Expect(line).ToContainTextAsync($"Nom : {organisation.CentreName} → Est {suffix}");
        await Assertions.Expect(line.Locator("time")).ToContainTextAsync(" à ");

        // A director at that centre, in English, reads the same entry in English.
        var colleagueEmail = await TestAccounts.CreateAccountAsync(fixture, $"journal-director-{suffix}", Role.Director, organisation.Id, organisation.CentreId);
        var colleague = await SignedInAsync(colleagueEmail);
        await OpenAsync(colleague, "/app/audit");
        var same = colleague.GetByTestId("audit-line").Filter(new() { HasText = $"Changed centre Est {suffix}" });
        await Assertions.Expect(same).ToContainTextAsync($"Name: {organisation.CentreName} → Est {suffix}");
        await Assertions.Expect(same.Locator("time")).ToContainTextAsync(" at ");
    }

    private static async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(new Uri(new Uri(page.Url), path).ToString());
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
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
