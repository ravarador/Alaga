using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.4, task 5c, in a real browser: a director whose account says French tries to
/// publish a document, saves a menu, sends an announcement, and opens daily reports and
/// observations, all in French, while an English colleague reads the same announcement in English.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OfficeContentFrenchScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task ADirectorInFrench_UsesTheFamilyContentScreensInFrench()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, $"Contenu{suffix}");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"contenu-director-{suffix}", Role.Director, organisation.Id, organisation.CentreId);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.Users.SingleAsync(u => u.Email == directorEmail)).Language = "fr";
            await db.SaveChangesAsync();
        }
        var director = await SignedInAsync(directorEmail);

        // Documents: the form's check, and nothing published yet.
        await OpenAsync(director, "/app/documents");
        await Assertions.Expect(director.GetByTestId("documents-none")).ToHaveTextAsync($"{organisation.CentreName} n'a pas encore publié de manuel des parents ou d'énoncé de programme.");
        var form = director.GetByTestId("document-publish");
        await form.GetByRole(AriaRole.Button, new() { Name = "Publier pour les familles" }).ClickAsync();
        // The title starts as the document's name, so only the PDF is missing.
        await Assertions.Expect(form.GetByTestId("document-problems")).ToHaveTextAsync("Choisissez le PDF à publier.");

        // Menus: this week, with one lunch saved.
        await OpenAsync(director, "/app/menus");
        await Assertions.Expect(director.GetByTestId("menu-week")).ToHaveTextAsync(new Regex(@"^Semaine du lundi \d{1,2} [a-zéèêëàâûôîç]+ \d{4} \(cette semaine\)$"));
        await director.GetByTestId("menu-day").First.Locator("input").First.FillAsync("Soupe aux lentilles");
        await director.GetByTestId("menu-day").First.Locator("input").First.BlurAsync();
        await director.GetByRole(AriaRole.Button, new() { Name = "Enregistrer le menu" }).ClickAsync();
        await Assertions.Expect(director.GetByTestId("menu-status")).ToHaveTextAsync("Menu enregistré. Les tablettes de classe affichent le menu du jour quand un repas est ajouté.");

        // Announcements: an empty one is refused, then one goes now.
        await OpenAsync(director, "/app/announcements");
        await Assertions.Expect(director.GetByTestId("no-announcements")).ToHaveTextAsync("Aucune annonce pour l'instant.");
        await director.GetByRole(AriaRole.Button, new() { Name = "Envoyer l'annonce maintenant" }).ClickAsync();
        await Assertions.Expect(director.GetByTestId("announcements-error")).ToHaveTextAsync("Donnez un titre à l'annonce.");
        await director.GetByLabel("Titre", new() { Exact = true }).FillAsync($"Fermé lundi {suffix}");
        await director.GetByLabel("Annonce", new() { Exact = true }).FillAsync("Le centre est fermé lundi pour le congé.");
        await director.GetByRole(AriaRole.Button, new() { Name = "Envoyer l'annonce maintenant" }).ClickAsync();
        await Assertions.Expect(director.GetByTestId("announcements-status")).ToHaveTextAsync("Envoyée, avec 0 courriels.");
        var sent = director.GetByTestId("announcement").Filter(new() { HasText = $"Fermé lundi {suffix}" });
        await Assertions.Expect(sent.GetByTestId("announcement-state")).ToContainTextAsync("Envoyée à toutes les familles le ");

        // Daily reports and observations.
        await OpenAsync(director, "/app/reports");
        await Assertions.Expect(director.Locator("#today-heading")).ToHaveTextAsync(new Regex(@"^Aujourd'hui, [a-zéèêëàâûôîç]+ \d{1,2} [a-zéèêëàâûôîç]+$"));
        await Assertions.Expect(director.GetByTestId("no-reports")).ToHaveTextAsync("Aucun enfant n'est arrivé aujourd'hui, alors il n'y a pas encore de rapports.");
        await OpenAsync(director, "/app/observations");
        await Assertions.Expect(director.GetByTestId("evidence-no-rooms")).ToHaveTextAsync("Il n'y a encore aucune salle que vous pouvez voir.");

        // An English colleague reads the same announcement in English.
        var colleagueEmail = await TestAccounts.CreateAccountAsync(fixture, $"contenu-colleague-{suffix}", Role.Director, organisation.Id, organisation.CentreId);
        var colleague = await SignedInAsync(colleagueEmail);
        await OpenAsync(colleague, "/app/announcements");
        var same = colleague.GetByTestId("announcement").Filter(new() { HasText = $"Fermé lundi {suffix}" });
        await Assertions.Expect(same.GetByTestId("announcement-state")).ToContainTextAsync("Sent to every family on ");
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
