using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.4, task 5c, in a real browser: a director whose account says French records a
/// hazard and tells the families, reads the drills and opens the inspection page in French, while
/// an English colleague reads the same hazard in English.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OfficeSafetyFrenchScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task ADirectorInFrench_RecordsAHazardAndReadsTheSafetyPagesInFrench()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, $"Securite{suffix}");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"securite-director-{suffix}", Role.Director, organisation.Id, organisation.CentreId);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.Users.SingleAsync(u => u.Email == directorEmail)).Language = "fr";
            await db.SaveChangesAsync();
        }

        var page = await SignedInAsync(directorEmail);
        await page.GotoAsync(WebUrl("/app/safety"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Sécurité");
        await Assertions.Expect(page.GetByTestId("safety-drill-status").First).ToContainTextAsync("Exercice d'incendie : ");

        // A hazard, with the form's checks, and the families told.
        var section = page.GetByTestId("safety-hazards");
        await Assertions.Expect(section.GetByTestId("safety-no-hazards")).ToHaveTextAsync("Aucun danger ouvert.");
        var form = section.GetByTestId("safety-hazard-form");
        await form.GetByRole(AriaRole.Button, new() { Name = "Enregistrer le danger" }).ClickAsync();
        await Assertions.Expect(form.GetByTestId("safety-hazard-problems")).ToContainTextAsync("Indiquez où il se trouve.");
        await form.GetByLabel("Où il se trouve").FillAsync("Aire de jeux, barrière nord");
        await form.GetByLabel("Nature du danger").FillAsync("Le loquet ne se ferme pas tout seul.");
        await form.GetByLabel("Ce qui a été fait ou sera fait").FillAsync("Un membre du personnel reste à la barrière.");
        await form.GetByRole(AriaRole.Button, new() { Name = "Enregistrer le danger" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("hazard-heading")).ToHaveTextAsync("Danger : Aire de jeux, barrière nord");
        var families = page.GetByTestId("hazard-families");
        await Assertions.Expect(families.GetByLabel("Message aux familles")).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("^Nous avons trouvé un danger à "));
        await families.GetByRole(AriaRole.Button, new() { Name = "Envoyer aux familles" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("hazard-status")).ToHaveTextAsync("Les familles ont été informées, avec 0 courriels.");
        await Assertions.Expect(page.GetByTestId("hazard-notice")).ToContainTextAsync("Les familles ont été informées le ");
        var hazardUrl = page.Url;

        // The inspection page.
        await page.GotoAsync(WebUrl("/app/inspection"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        // No handbook or program statement is published in a new organisation: two things to look at.
        await Assertions.Expect(page.GetByTestId("inspection-summary")).ToContainTextAsync(" : 2 points à examiner.");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Manuel des parents et énoncé de programme (2)" })).ToBeVisibleAsync();

        // A colleague in English reads the same hazard in English.
        var colleagueEmail = await TestAccounts.CreateAccountAsync(fixture, $"securite-colleague-{suffix}", Role.Director, organisation.Id, organisation.CentreId);
        var colleague = await SignedInAsync(colleagueEmail);
        await colleague.GotoAsync(hazardUrl);
        await Assertions.Expect(colleague.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(colleague.GetByTestId("hazard-heading")).ToHaveTextAsync("Hazard: Aire de jeux, barrière nord");
        await Assertions.Expect(colleague.GetByTestId("hazard-notice")).ToContainTextAsync("The families were told on ");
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
