using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.4, task 5b, in a real browser: a director whose account says French works on the
/// rooms, the children list and a child's page in French, including a warning from the room
/// check, the immunization reminder and a form check.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OfficeChildrenFrenchScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task ADirectorInFrench_SeesRoomsChildrenAndAChildsPageInFrench()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, $"Bureau{suffix}");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"bureau-director-{suffix}", Role.Director, organisation.Id, organisation.CentreId);
        var childId = Guid.NewGuid();
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var director = await db.Users.SingleAsync(u => u.Email == directorEmail);
            director.Language = "fr";
            var now = DateTimeOffset.UtcNow;
            var room = new Room
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees",
                AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, SleepCheckMinutes = 15, CreatedAtUtc = now,
            };
            db.Rooms.Add(room);
            // Started a month ago with no immunization record: the reminder shows.
            db.Children.Add(new Child
            {
                Id = childId, OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id,
                FirstName = "Chloé", LastName = "Tremblay", DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-20)),
                StartDate = DateOnly.FromDateTime(DateTime.Today.AddMonths(-1)), CreatedAtUtc = now,
            });
            await db.SaveChangesAsync();
        }

        var page = await SignedInAsync(directorEmail);
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr");

        // Rooms: the table, the room's sleep checks, and the room check's warning after a change.
        await page.GotoAsync(WebUrl("/app/rooms"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Salles");
        await Assertions.Expect(page.GetByRole(AriaRole.Columnheader, new() { Name = "Groupe d'âge" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("room-sleep-checks")).ToHaveTextAsync("Toutes les 15 minutes");
        await Assertions.Expect(page.GetByTestId("room-rest-period")).ToHaveTextAsync("Aucune");
        await page.GetByRole(AriaRole.Button, new() { Name = "Modifier Busy Bees" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Modifier Busy Bees" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByLabel("Nom de la salle")).ToHaveValueAsync("Busy Bees");
        await page.GetByLabel("Capacité autorisée").FillAsync("20");
        await page.GetByRole(AriaRole.Button, new() { Name = "Enregistrer les modifications" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("room-warning")).ToHaveTextAsync(
            "La capacité de 20 dépasse le groupe maximal de 15 pour les salles « tout-petits ».");

        // Children: the immunization reminder.
        await page.GotoAsync(WebUrl("/app/children"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Enfants");
        await Assertions.Expect(page.GetByTestId("immunization-summary")).ToContainTextAsync(
            "1 enfant a besoin d'un dossier d'immunisation ou d'une exemption maintenant");

        // The child's page: the immunization state, an empty section, and a form check.
        await page.GotoAsync(WebUrl($"/app/children/{childId}"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("child-name")).ToHaveTextAsync("Chloé Tremblay");
        await Assertions.Expect(page.GetByTestId("immunization-state")).ToHaveTextAsync(
            "Aucun dossier d'immunisation ni exemption au dossier. Le Règl. de l'Ont. 137/15, art. 35 en demande un avant qu'un enfant commence.");
        await Assertions.Expect(page.GetByTestId("no-contacts")).ToHaveTextAsync("Aucun parent ou tuteur ni contact pour l'instant.");
        await Assertions.Expect(page.GetByTestId("no-observations")).ToHaveTextAsync("Aucune observation de Chloé Tremblay pour l'instant.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Ajouter le contact" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Entrez le nom du contact.")).ToBeVisibleAsync();

        // A colleague in English sees the same child in English.
        var colleagueEmail = await TestAccounts.CreateAccountAsync(fixture, $"bureau-colleague-{suffix}", Role.Director, organisation.Id, organisation.CentreId);
        var colleague = await SignedInAsync(colleagueEmail);
        await colleague.GotoAsync(WebUrl($"/app/children/{childId}"));
        await Assertions.Expect(colleague.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(colleague.GetByTestId("no-contacts")).ToHaveTextAsync("No guardians or contacts yet.");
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
