using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.4, task 1, in a real browser: someone switches the sign-in page to French, signs
/// in and works in French, including once the page is interactive. A choice made while signed in
/// is kept on their account, so it follows them to another device; someone else stays in English.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class LanguageScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task AnOwner_WorksInFrench_OnEveryDevice_WhileAColleagueStaysInEnglish()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, $"Langue{suffix}");
        var colleagueEmail = await TestAccounts.CreateAccountAsync(fixture, $"langue-director-{suffix}", Role.Director, organisation.Id, organisation.CentreId);

        // On the sign-in page, before signing in: the switch changes this device's language.
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Sign in");
        await page.GetByTestId("language-choice").ClickAsync();
        await page.WaitForURLAsync(WebUrl("/signin"));
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Se connecter");
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr");
        await Assertions.Expect(page.GetByTestId("language-choice")).ToHaveTextAsync("English");

        // A wrong password says so in French, and the form checks are in French.
        await page.GetByRole(AriaRole.Button, new() { Name = "Se connecter", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator(".validation-message").First).ToHaveTextAsync("Entrez votre courriel.");
        await page.GetByLabel("Courriel").FillAsync(organisation.OwnerEmail);
        await page.GetByLabel("Mot de passe").FillAsync("not the password");
        await page.GetByRole(AriaRole.Button, new() { Name = "Se connecter", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("signin-error")).ToHaveTextAsync("Ce courriel et ce mot de passe ne correspondent à aucun compte.");

        await page.GetByLabel("Mot de passe").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Se connecter", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);

        // Once the page is interactive, it is still in French: the connection has the language too.
        await Assertions.Expect(page.Locator("main")).ToHaveAttributeAsync("data-render-mode", "interactive");
        var menu = page.GetByTestId("menu");
        await Assertions.Expect(menu.GetByRole(AriaRole.Link, new() { Name = "Aujourd'hui", Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Se déconnecter" })).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("h1")).ToContainTextAsync("Bienvenue,");
        await menu.GetByRole(AriaRole.Link, new() { Name = "Personnes", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/people"));
        await Assertions.Expect(menu.GetByRole(AriaRole.Link, new() { Name = "Journal d'audit", Exact = true })).ToBeVisibleAsync();

        // Only the device chose French so far; the account hasn't.
        Assert.Null(await LanguageOfAsync(organisation.OwnerEmail));

        // Switching while signed in comes back to the same page and keeps the choice on the account.
        await page.GetByTestId("language-choice").ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/people"));
        await Assertions.Expect(menu.GetByRole(AriaRole.Link, new() { Name = "People", Exact = true })).ToBeVisibleAsync();
        Assert.Equal("en", await LanguageOfAsync(organisation.OwnerEmail));
        await page.GetByTestId("language-choice").ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/people"));
        await Assertions.Expect(menu.GetByRole(AriaRole.Link, new() { Name = "Personnes", Exact = true })).ToBeVisibleAsync();
        Assert.Equal("fr", await LanguageOfAsync(organisation.OwnerEmail));

        // Signing out lands on the sign-in page in French.
        await page.GetByRole(AriaRole.Button, new() { Name = "Se déconnecter" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("signed-out")).ToHaveTextAsync("Vous êtes déconnecté.");

        // On another device, which never chose, the sign-in page is in English, and the app is in
        // French as soon as the owner signs in.
        var other = await SignedInAsync(organisation.OwnerEmail);
        await Assertions.Expect(other.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Aujourd'hui", Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(other.Locator("html")).ToHaveAttributeAsync("lang", "fr");

        // A colleague in the same organisation stays in English.
        var colleague = await SignedInAsync(colleagueEmail);
        await Assertions.Expect(colleague.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Today", Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(colleague.Locator("html")).ToHaveAttributeAsync("lang", "en");
        await Assertions.Expect(colleague.GetByTestId("language-choice")).ToHaveTextAsync("Français");
        Assert.Null(await LanguageOfAsync(colleagueEmail));
    }

    [Fact]
    public async Task TheSwitch_GoesBackOnlyToAPageOfThisSite()
    {
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl("/forgot-password"));
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Reset your password");

        // A changed form that asks to go to another site is sent to the app instead, which asks
        // someone signed out to sign in.
        await page.Locator("input[name=returnUrl]").EvaluateAsync("input => input.value = '//example.com/'");
        await page.GetByTestId("language-choice").ClickAsync();
        await page.WaitForURLAsync(url => url.StartsWith(WebUrl("/signin"), StringComparison.Ordinal));
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Se connecter");

        // The other account pages follow the device's language.
        await page.GotoAsync(WebUrl("/forgot-password"));
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Réinitialiser votre mot de passe");
        await page.GotoAsync(WebUrl("/reset-password"));
        await Assertions.Expect(page.GetByTestId("reset-error")).ToContainTextAsync("Ce lien est incomplet.");
    }

    [Fact]
    public async Task AnAccount_KeepsOnlyEnglishOrFrench()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, $"Langues{suffix}");
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var user = await db.Users.SingleAsync(u => u.Email == organisation.OwnerEmail);
        user.Language = "es";
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_AspNetUsers_Language", error.InnerException?.Message, StringComparison.Ordinal);
    }

    private async Task<string?> LanguageOfAsync(string email)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        return await db.Users.Where(u => u.Email == email).Select(u => u.Language).SingleAsync();
    }

    private async Task<IPage> NewPageAsync()
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        return await context.NewPageAsync();
    }

    private async Task<IPage> SignedInAsync(string email)
    {
        var page = await NewPageAsync();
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
