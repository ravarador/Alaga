using Alaga.Data.Demo;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.4, task 5c, in a real browser: an owner whose account says French sets a centre's
/// hours and adds a centre on Organisation, and invites an educator on People, with the form
/// checks in French, while an English colleague reads the same people list in English.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OfficePeopleFrenchScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task AnOwnerInFrench_SetsUpTheOrganisationAndInvitesSomeoneInFrench()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, $"Personnes{suffix}");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.Users.SingleAsync(u => u.Email == organisation.OwnerEmail)).Language = "fr";
            await db.SaveChangesAsync();
        }

        // Organisation: the hours, then a new centre.
        var owner = await SignedInAsync(organisation.OwnerEmail);
        await OpenAsync(owner, "/app/organisation");
        await Assertions.Expect(owner.Locator("h1")).ToHaveTextAsync("Organisation");
        await Assertions.Expect(owner.GetByTestId("centre-hours")).ToHaveTextAsync("Non précisé");
        await owner.GetByRole(AriaRole.Button, new() { Name = $"Modifier les heures de {organisation.CentreName}" }).ClickAsync();
        await Assertions.Expect(owner.GetByLabel("Fuseau horaire")).ToContainTextAsync("Heure de l'Est (la majeure partie de l'Ontario)");
        await owner.GetByLabel("Ouverture").FillAsync("07:00");
        await owner.GetByLabel("Fermeture").FillAsync("18:00");
        await owner.GetByRole(AriaRole.Button, new() { Name = "Enregistrer les heures" }).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("setup-status")).ToHaveTextAsync("Les heures d'ouverture ont été enregistrées.");
        await Assertions.Expect(owner.GetByTestId("centre-hours")).ToHaveTextAsync("7 h 00 à 18 h 00, heure de l'Est");

        await owner.GetByRole(AriaRole.Button, new() { Name = "Ajouter le centre" }).ClickAsync();
        await Assertions.Expect(owner.GetByText("Entrez un nom.")).ToBeVisibleAsync();
        await owner.GetByLabel("Nom du centre").FillAsync($"Nord {suffix}");
        await owner.GetByRole(AriaRole.Button, new() { Name = "Ajouter le centre" }).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("setup-status")).ToHaveTextAsync($"Nord {suffix} a été ajouté.");

        // People: an educator at the first centre, with the form's checks first.
        await OpenAsync(owner, "/app/people");
        await Assertions.Expect(owner.Locator("h1")).ToHaveTextAsync("Personnes");
        await owner.GetByRole(AriaRole.Button, new() { Name = "Envoyer l'invitation" }).ClickAsync();
        await Assertions.Expect(owner.GetByText("Entrez son nom.")).ToBeVisibleAsync();
        var educatorEmail = $"educatrice-{suffix}@example.com";
        await owner.GetByLabel("Nom", new() { Exact = true }).FillAsync("Camille Roy");
        await owner.GetByLabel("Courriel").FillAsync(educatorEmail);
        await owner.GetByLabel("Rôle").SelectOptionAsync(new SelectOptionValue { Label = "Éducateur" });
        await owner.GetByLabel("Centre", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = organisation.CentreName });
        await owner.GetByRole(AriaRole.Button, new() { Name = "Envoyer l'invitation" }).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("invite-result")).ToHaveTextAsync($"Invitation envoyée à {educatorEmail}.");
        var row = owner.GetByTestId("people").Locator("tr").Filter(new() { HasText = educatorEmail });
        await Assertions.Expect(row).ToContainTextAsync("Éducateur");
        await Assertions.Expect(row).ToContainTextAsync("Invité");

        // An English colleague reads the same list in English.
        var colleagueEmail = await TestAccounts.CreateAccountAsync(fixture, $"personnes-director-{suffix}", Alaga.Data.Entities.Role.Director, organisation.Id, organisation.CentreId);
        var colleague = await SignedInAsync(colleagueEmail);
        await OpenAsync(colleague, "/app/people");
        var same = colleague.GetByTestId("people").Locator("tr").Filter(new() { HasText = educatorEmail });
        await Assertions.Expect(same).ToContainTextAsync("Educator");
        await Assertions.Expect(same).ToContainTextAsync("Invited");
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
