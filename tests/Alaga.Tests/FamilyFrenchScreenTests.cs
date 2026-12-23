using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.4, task 2, in a real browser: a parent who chose French reads their child's pages in
/// French, authorizes a medication (with the form's checks in French), and writes to the centre,
/// while the centre's staff, in English, see the same child in English.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class FamilyFrenchScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task AFrenchSpeakingParent_ReadsAndActsInFrench_WhileTheCentreStaysInEnglish()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, $"Famille{suffix}");
        var parentEmail = await TestAccounts.CreateAccountAsync(fixture, $"famille-parent-{suffix}", Role.Parent, organisation.Id, organisation.CentreId);
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"famille-director-{suffix}", Role.Director, organisation.Id, organisation.CentreId);

        var childId = Guid.NewGuid();
        // The centre's today, in Ontario: the runner's own date is a day ahead from 7 PM in Toronto
        // (midnight UTC), when a medication starting "today" would read as starting later.
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var parent = await db.Users.SingleAsync(u => u.Email == parentEmail);
            parent.Language = "fr";
            var contactId = Guid.NewGuid();
            db.Children.Add(new Child
            {
                Id = childId, OrganisationId = organisation.Id, CentreId = organisation.CentreId, FirstName = "Chloé", LastName = "Tremblay",
                DateOfBirth = today.AddMonths(-18).AddDays(-3), CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            db.Contacts.Add(new Contact { Id = contactId, OrganisationId = organisation.Id, FullName = "Sophie Tremblay", UserId = parent.Id, CreatedAtUtc = DateTimeOffset.UtcNow });
            db.ChildContacts.Add(new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = childId, ContactId = contactId,
                Relationship = "Mère", IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            db.HealthAlerts.Add(new HealthAlert
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = childId, Kind = HealthAlertKind.Allergy,
                Name = "Arachides", IsSevere = true, CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        // Signed in, the parent's account says French, so their pages are in French from the start.
        var page = await SignedInAsync(parentEmail);
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr");
        await page.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Mes enfants", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/family"));
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Mes enfants");
        var card = page.GetByTestId("family-child");
        await Assertions.Expect(card).ToContainTextAsync("18 mois");
        await Assertions.Expect(page.GetByTestId("family-email-settings-link")).ToHaveTextAsync("Courriels et notifications");

        await card.GetByRole(AriaRole.Link).ClickAsync();
        await page.WaitForURLAsync(WebUrl($"/app/family/{childId}"));
        await Assertions.Expect(page.GetByTestId("child-name")).ToHaveTextAsync("Chloé Tremblay");
        await Assertions.Expect(page.GetByTestId("child-room")).ToHaveTextAsync("Pas encore dans une salle");
        await Assertions.Expect(page.GetByTestId("alert")).ToContainTextAsync("Allergie, grave");
        await Assertions.Expect(page.GetByTestId("no-current-medication")).ToHaveTextAsync("Le centre n'a aucun médicament à donner à Chloé.");
        await Assertions.Expect(page.GetByTestId("family-photo-consent")).ToContainTextAsync("Pas encore inscrit");
        await Assertions.Expect(page.GetByTestId("no-reports")).ToContainTextAsync("Aucun rapport quotidien");

        // Authorizing a medication: the checks, and then the authorization, read in French.
        await page.GetByTestId("family-medications-link").ClickAsync();
        await page.WaitForURLAsync(WebUrl($"/app/family/{childId}/medications"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Autoriser", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("medication-problem")).ToHaveTextAsync("Indiquez quel médicament, comme sur son étiquette.");
        await page.GetByLabel("Médicament, comme sur l'étiquette").FillAsync("Amoxicilline");
        await page.GetByLabel("Quantité à chaque fois").FillAsync("5 mL");
        await page.GetByLabel("Heure", new() { Exact = true }).FillAsync("13:30");
        await page.GetByLabel("Premier jour").FillAsync(today.ToString("yyyy-MM-dd"));
        await page.GetByLabel("Dernier jour").FillAsync(today.AddDays(2).ToString("yyyy-MM-dd"));
        await page.GetByLabel("Entrez votre nom complet pour signer").FillAsync("Sophie Tremblay");
        await page.GetByRole(AriaRole.Button, new() { Name = "Autoriser", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("medication-problem")).ToHaveTextAsync("Cochez la case pour indiquer que vous autorisez le centre à le donner.");
        await page.Locator("#medication-authorize").CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Autoriser", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("medication-authorized-now")).ToContainTextAsync("Merci.");
        await Assertions.Expect(page.GetByTestId("family-medication-state")).ToHaveTextAsync("En cours");
        await Assertions.Expect(page.GetByTestId("family-medication-schedule")).ToHaveTextAsync("5 mL à 13 h 30");

        // A message to the centre, signed "Vous".
        await page.GotoAsync(WebUrl($"/app/family/{childId}/messages"));
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Messages au sujet de Chloé Tremblay");
        await page.GetByRole(AriaRole.Button, new() { Name = "Envoyer", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("family-message-problem")).ToHaveTextAsync("Écrivez d'abord un message.");
        await page.GetByLabel($"Écrire à {organisation.CentreName}").FillAsync("Bonjour, Chloé a bien dormi.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Envoyer", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("family-message").Last).ToContainTextAsync("Vous");

        // The director, in English, sees the same child and medication in English.
        var director = await SignedInAsync(directorEmail);
        await director.GotoAsync(WebUrl($"/app/children/{childId}"));
        await Assertions.Expect(director.Locator("html")).ToHaveAttributeAsync("lang", "en");
        await Assertions.Expect(director.Locator("main")).ToContainTextAsync("18 months");
        await Assertions.Expect(director.Locator("main")).ToContainTextAsync("Amoxicilline");
        await Assertions.Expect(director.Locator("main")).ToContainTextAsync("5 mL at 1:30 PM");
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
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
