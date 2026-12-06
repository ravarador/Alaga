using System.Net.Http.Json;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.4, task 5c, in a real browser: a family opens a centre's inquiry form signed out,
/// switches it to French, is told in French what is missing, sends it and gets the email in French;
/// the director, whose account says French, reads the inquiry on Enrollment in French, while an
/// English colleague reads the same inquiry in English.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OfficeEnrollmentFrenchScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task AFamilyAsksInFrench_AndADirectorInFrenchReadsTheWaitlistInFrench()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, $"Inscription{suffix}");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"inscription-director-{suffix}", Role.Director, organisation.Id, organisation.CentreId);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.Users.SingleAsync(u => u.Email == directorEmail)).Language = "fr";
            await db.SaveChangesAsync();
        }

        var director = await SignedInAsync(directorEmail);
        await director.GotoAsync(WebUrl("/app/enrollment"));
        await Assertions.Expect(director.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(director.Locator("h1")).ToHaveTextAsync("Inscriptions");
        await Assertions.Expect(director.GetByTestId("no-inquiries")).ToHaveTextAsync("Personne n'attend.");
        await Assertions.Expect(director.GetByTestId("no-policy")).ToHaveTextAsync($"{organisation.CentreName} n'a pas encore de politique de liste d'attente.");
        var link = (await director.GetByTestId("inquiry-link").TextContentAsync())!.Trim();

        // Signed out, on a phone-sized screen: the form's own switch turns it to French.
        var child = $"Léa{suffix}";
        var parentEmail = $"lea-{suffix}@family.example";
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 390, Height = 844 } });
        var family = await context.NewPageAsync();
        await family.GotoAsync(link);
        await Assertions.Expect(family.GetByRole(AriaRole.Heading, new() { Name = $"Ask {organisation.CentreName} about a place" })).ToBeVisibleAsync();
        await family.GetByTestId("language-choice").ClickAsync();
        await Assertions.Expect(family.GetByRole(AriaRole.Heading, new() { Name = $"Demander une place à {organisation.CentreName}" })).ToBeVisibleAsync();
        await Assertions.Expect(family.GetByTestId("language-choice")).ToHaveTextAsync("English");

        await family.GetByRole(AriaRole.Button, new() { Name = "Envoyer la demande" }).ClickAsync();
        var problems = family.GetByTestId("inquiry-problems");
        await Assertions.Expect(problems).ToContainTextAsync("Entrez le prénom et le nom de votre enfant.");
        await Assertions.Expect(problems).ToContainTextAsync("Cochez la case pour permettre au centre de garder ces renseignements et de communiquer avec vous.");

        var today = DateOnly.FromDateTime(DateTime.Today);
        await family.GetByLabel("Prénom").FillAsync(child);
        await family.GetByLabel("Nom", new() { Exact = true }).FillAsync("Gagnon");
        await family.GetByLabel("Date de naissance (ou date prévue)").FillAsync(today.AddYears(-2).ToString("yyyy-MM-dd"));
        await family.GetByLabel("Date de début").FillAsync(today.AddMonths(4).ToString("yyyy-MM-dd"));
        await family.GetByLabel("lundi").CheckAsync();
        await family.GetByLabel("jeudi").CheckAsync();
        await family.GetByLabel("Votre nom").FillAsync("Julie Gagnon");
        await family.GetByLabel("Courriel").FillAsync(parentEmail);
        await family.GetByLabel(new System.Text.RegularExpressions.Regex("peut garder ces renseignements")).CheckAsync();
        await family.GetByRole(AriaRole.Button, new() { Name = "Envoyer la demande" }).ClickAsync();
        await Assertions.Expect(family.GetByTestId("inquiry-sent")).ToContainTextAsync($"{organisation.CentreName} a reçu votre demande");
        await context.DisposeAsync();

        using (var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") })
        {
            var emails = await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
            var email = Assert.Single(emails, m => m.To == parentEmail);
            Assert.Equal($"Votre demande à {organisation.CentreName}", email.Subject);
        }

        // The director reads it in French.
        await director.ReloadAsync();
        await Assertions.Expect(director.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var inquiry = director.GetByTestId("inquiry").Filter(new() { HasText = child });
        await Assertions.Expect(inquiry).ToContainTextAsync($"{child} Gagnon");
        await Assertions.Expect(inquiry).ToContainTextAsync("Début souhaité");
        await Assertions.Expect(inquiry).ToContainTextAsync("lundi, jeudi");
        await Assertions.Expect(director.GetByTestId("waitlist-group").First).ToContainTextAsync("(1 en attente)");

        // An English colleague reads the same inquiry in English.
        var colleagueEmail = await TestAccounts.CreateAccountAsync(fixture, $"inscription-colleague-{suffix}", Role.Director, organisation.Id, organisation.CentreId);
        var colleague = await SignedInAsync(colleagueEmail);
        await colleague.GotoAsync(WebUrl("/app/enrollment"));
        await Assertions.Expect(colleague.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var same = colleague.GetByTestId("inquiry").Filter(new() { HasText = child });
        await Assertions.Expect(same).ToContainTextAsync("Wants to start");
        await Assertions.Expect(same).ToContainTextAsync("Monday, Thursday");
    }

    private sealed record OutboxMessage(string To, string Subject, string Body, string? Link);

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
