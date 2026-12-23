using System.Net.Http.Json;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Ratios.Localization;
using Alaga.Web.Localization;
using Microsoft.Playwright;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.4, task 6: the build plan's 4.4 checklist, in a real browser, on the demo data.
/// "Switch any user to French; every screen, email and PDF follows": a director at the demo centre
/// presses "Français" in the header, and every page in their menu is then in French (each page's
/// title is the French of the title an English colleague sees), as is a room's records PDF.
/// "A French-speaking parent receives system notices in French from an English-speaking centre":
/// an English director sends Busy Bees an announcement; Camille Gagnon, Chloe's mother, whose
/// account is in French, gets the email in French, while the demo parent, Maya's mother, gets it in
/// English, and Camille's own pages are in French.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class FrenchChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheDemo_WalksThroughThe44Checklist()
    {
        // Two directors of their own at the demo centre, so the demo logins keep their language.
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var frenchEmail = await TestAccounts.CreateAccountAsync(fixture, $"french-{suffix}", Role.Director, DemoData.OrganisationId, DemoData.CentreId);
        var englishEmail = await TestAccounts.CreateAccountAsync(fixture, $"english-{suffix}", Role.Director, DemoData.OrganisationId, DemoData.CentreId);

        // 1. Switch any user to French: the header's switch, once.
        var french = await SignedInAsync(frenchEmail);
        await Assertions.Expect(french.GetByTestId("language-choice")).ToHaveTextAsync("Français");
        await french.GetByTestId("language-choice").ClickAsync();
        await Assertions.Expect(french.Locator("html")).ToHaveAttributeAsync("lang", "fr");
        await Assertions.Expect(french.GetByTestId("language-choice")).ToHaveTextAsync("English");
        var english = await SignedInAsync(englishEmail);

        // Every screen in the menu follows: its title is the French of the English one.
        var paths = await MenuPathsAsync(french);
        Assert.Equal(await MenuPathsAsync(english), paths);
        Assert.True(paths.Count >= 15, $"Only {paths.Count} menu items: {string.Join(", ", paths)}");
        foreach (var path in paths)
        {
            await OpenAsync(english, path);
            var englishTitle = await english.TitleAsync();
            var name = englishTitle.Split(" · ")[0];
            var expected = Languages.In(Languages.French, () => Words.Of(name)) + " · " + englishTitle.Split(" · ")[1];
            await OpenAsync(french, path);
            Assert.True(expected == await french.TitleAsync(), $"{path}: \"{await french.TitleAsync()}\", not \"{expected}\"");
            await Assertions.Expect(french.Locator("html")).ToHaveAttributeAsync("lang", "fr");
        }

        // And a PDF: Busy Bees' records for last month.
        await OpenAsync(french, "/app/inspection");
        var pack = french.GetByTestId("inspection-pack");
        await pack.GetByLabel("Salle").SelectOptionAsync(new SelectOptionValue { Label = "Busy Bees" });
        var download = await french.RunAndWaitForDownloadAsync(() => pack.GetByTestId("inspection-pack-download").ClickAsync());
        using (var document = PdfDocument.Open(await File.ReadAllBytesAsync((await download.PathAsync())!)))
        {
            var text = string.Join(" ", document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
            // Read word by word, the no-break space before the colon comes back as a plain one.
            Assert.Contains("Busy Bees : dossiers, du ", text);
            Assert.DoesNotContain("records,", text);
        }

        // 2. An English director sends Busy Bees an announcement.
        var title = $"Splash day {suffix}";
        await OpenAsync(english, "/app/announcements");
        await english.GetByLabel("To", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "The families in Busy Bees" });
        await english.GetByLabel("Title", new() { Exact = true }).FillAsync(title);
        await english.GetByLabel("Announcement", new() { Exact = true }).FillAsync("Bring a swimsuit and a towel on Friday.");
        await english.GetByRole(AriaRole.Button, new() { Name = "Send the announcement now" }).ClickAsync();
        await Assertions.Expect(english.GetByTestId("announcements-status")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(@"^Sent, with \d+ emails?\.$"));

        // Chloe's mother gets it in French; Maya's mother in English.
        using (var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") })
        {
            var emails = await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
            var toCamille = Assert.Single(emails, m => m.To == DemoData.FrenchParent.Email && m.Subject.EndsWith(title, StringComparison.Ordinal));
            Assert.Contains("a envoyé ceci aux familles de la salle Busy Bees :", toCamille.Body);
            Assert.Contains("Envoyé à ", toCamille.Body);
            var toMaya = Assert.Single(emails, m => m.To == "parent@demo.alaga.test" && m.Subject.EndsWith(title, StringComparison.Ordinal));
            Assert.Contains("sent this to the families in Busy Bees:", toMaya.Body);
        }

        // Camille signs in to Alaga in French, and finds it there too.
        var camille = await SignedInAsync(DemoData.FrenchParent.Email, familyPage: true);
        await camille.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(camille.Locator("html")).ToHaveAttributeAsync("lang", "fr");
        await Assertions.Expect(camille.Locator("h1")).ToHaveTextAsync("Mes enfants");
        await Assertions.Expect(camille.Locator("main")).ToContainTextAsync("Chloe Gagnon");
        await Assertions.Expect(camille.Locator("main")).ToContainTextAsync(title);
    }

    private static async Task<List<string>> MenuPathsAsync(IPage page)
    {
        var links = page.GetByTestId("menu").Locator("a[href]");
        var hrefs = new List<string>();
        foreach (var link in await links.AllAsync())
        {
            var href = await link.GetAttributeAsync("href");
            if (href is not null && href.TrimStart('/').StartsWith("app", StringComparison.Ordinal))
            {
                hrefs.Add("/" + href.TrimStart('/'));
            }
        }
        return hrefs.Distinct().ToList();
    }

    private static async Task OpenAsync(IPage page, string path)
    {
        // Most pages turn interactive; a few (such as a family's) are server-rendered only.
        await page.GotoAsync(new Uri(new Uri(page.Url), path).ToString());
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        // On failure, show the page's text, such as the exception on an error page.
        Assert.True(await page.Locator("main").CountAsync() > 0, $"{path} has no main: {await page.Locator("body").InnerTextAsync()}");
    }

    private sealed record OutboxMessage(string To, string Subject, string Body, string? Link);

    private async Task<IPage> SignedInAsync(string email, bool familyPage = false)
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        if (familyPage)
        {
            await page.WaitForURLAsync(url => url.Contains("/app", StringComparison.Ordinal));
        }
        else
        {
            await page.WaitForURLAsync(WebUrl("/app"));
        }
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
