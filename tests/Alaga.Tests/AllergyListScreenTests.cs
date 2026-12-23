using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// The list of allergies and food restrictions a centre puts up (gaps in the plan, task 10), in a real
/// browser: a director prints it and says it is up, a new allergy makes it out of date wherever the director
/// looks, the tablet has the whole centre's list without a connection, and nobody else opens it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AllergyListScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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

    private sealed record Place(TestOrganisation Organisation, Guid Iris, Guid Theo, string DirectorEmail, string ParentEmail);

    [Fact]
    public async Task ADirectorPutsTheListUp_AndANewAllergyMakesItOutOfDate()
    {
        var place = await SavedPlaceAsync("AllergyList");
        var office = await SignedInAsync(place.DirectorEmail);

        // From the menus: what to put up, and what the province asks for.
        await office.GotoAsync(WebUrl("/app/menus"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("menu-posted-rule")).ToContainTextAsync("O. Reg. 137/15, s. 43(1)");
        await Assertions.Expect(office.GetByTestId("menu-allergy-list-to-do")).ToHaveTextAsync("Nobody has said yet that the list is up.");
        var lunch = office.GetByTestId("menu-day").First.GetByRole(AriaRole.Textbox).Nth(2);
        await lunch.FillAsync("Lentil soup");
        await lunch.BlurAsync();
        await Assertions.Expect(office.GetByTestId("menu-unsaved")).ToBeVisibleAsync();
        await Assertions.Expect(office.GetByTestId("menu-print")).ToHaveCountAsync(0);
        await office.GetByRole(AriaRole.Button, new() { Name = "Save the menu" }).ClickAsync();
        Assert.Contains("Lunch: Lentil soup", await TextOfAsync(office, office.GetByTestId("menu-print")), StringComparison.Ordinal);

        await office.GetByTestId("menu-allergy-list").GetByRole(AriaRole.Link).ClickAsync();
        await office.WaitForURLAsync(WebUrl($"/app/menus/allergies?centre={place.Organisation.CentreId}"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("allergies-intro")).ToContainTextAsync("O. Reg. 137/15, s. 43(3)");
        await Assertions.Expect(office.GetByTestId("allergies-child")).ToHaveTextAsync(["Iris Novak Allergy: Peanuts (severe) Dietary need: No pork"], AsShown);
        await Assertions.Expect(office.GetByTestId("allergies-standing")).ToContainTextAsync("Nobody has said yet that the list is up.");
        var printed = await TextOfAsync(office, office.GetByTestId("allergies-print"));
        Assert.Contains("Iris Novak Allergy: Peanuts (severe) Dietary need: No pork", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("Theo", printed, StringComparison.Ordinal);

        await office.GetByTestId("allergies-up").ClickAsync();
        await Assertions.Expect(office.GetByTestId("allergies-standing")).ToContainTextAsync("Nothing on it has changed since.");
        await Assertions.Expect(office.GetByTestId("allergies-up")).ToHaveCountAsync(0);

        // An allergy added on a child's page says at once that the list on the wall lacks it; a medical condition doesn't.
        await office.GotoAsync(WebUrl($"/app/children/{place.Theo}"));
        await IsReadyAsync(office);
        await AddAlertAsync(office, "Medical condition", "Asthma");
        await Assertions.Expect(office.GetByTestId("child-allergy-list")).ToHaveCountAsync(0);
        await AddAlertAsync(office, "Allergy", "Eggs");
        await Assertions.Expect(office.GetByTestId("child-allergy-list")).ToContainTextAsync("Print it again and replace every copy.");
        await office.GetByTestId("child-allergy-list").GetByRole(AriaRole.Link).ClickAsync();
        await Assertions.Expect(office.GetByTestId("allergies-child")).ToHaveCountAsync(2);
        await IsReadyAsync(office);

        await office.GotoAsync(WebUrl("/app/inspection"));
        await Assertions.Expect(office.GetByTestId("inspection-allergy-list")).ToContainTextAsync("Print it again and replace every copy.");
        await office.GetByTestId("inspection-allergy-list").GetByRole(AriaRole.Link).ClickAsync();
        // Inspection is live too, until the list opens: so first the new page, then whether it is live, then what it read.
        await Assertions.Expect(office.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Allergy list");
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("allergies-child")).ToHaveCountAsync(2);

        // Changed by somebody else while this page was open: the list printed from it isn't the one to put up.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            await db.HealthAlerts.Where(a => a.ChildId == place.Theo && a.Name == "Eggs").ExecuteUpdateAsync(a => a.SetProperty(x => x.IsSevere, true));
        }
        await office.GetByTestId("allergies-up").ClickAsync();
        await Assertions.Expect(office.GetByTestId("allergies-problem")).ToHaveTextAsync("The list changed while you had it open. Print it again, and put that one up.");
        await Assertions.Expect(office.GetByTestId("allergies-child").Filter(new() { HasText = "Theo" })).ToContainTextAsync("Allergy: Eggs (severe)");
        await office.GetByTestId("allergies-up").ClickAsync();
        await Assertions.Expect(office.GetByTestId("allergies-standing")).ToContainTextAsync("Nothing on it has changed since.");
        await Assertions.Expect(office.GetByTestId("allergies-problem")).ToHaveCountAsync(0);
        await office.SetViewportSizeAsync(390, 844);
        Assert.True(await office.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"), "The page is wider than a phone.");

        // A parent opens neither the page nor its papers.
        var parent = await SignedInAsync(place.ParentEmail);
        foreach (var path in new[] { "/app/menus/allergies", $"/app/menus/allergies/{place.Organisation.CentreId}.pdf", $"/app/menus/{place.Organisation.CentreId}/2027-01-04.pdf" })
        {
            var response = await parent.Context.APIRequest.GetAsync(WebUrl(path));
            Assert.DoesNotContain("Iris", await response.TextAsync(), StringComparison.Ordinal);
            Assert.NotEqual("application/pdf", response.Headers.GetValueOrDefault("content-type"));
        }
    }

    [Fact]
    public async Task TheTabletHasTheWholeCentresList()
    {
        var place = await SavedPlaceAsync("AllergyTablet");
        var tablet = await UnlockedTabletAsync(place);

        await tablet.GetByTestId("allergies-button").ClickAsync();

        var panel = tablet.GetByTestId("allergies-panel");
        await Assertions.Expect(panel.GetByRole(AriaRole.Heading, new() { Level = 3 })).ToHaveTextAsync($"Allergies and food restrictions: {place.Organisation.CentreName}");
        await Assertions.Expect(panel.GetByTestId("allergies-child")).ToHaveTextAsync(["Iris Novak Allergy: Peanuts (severe) Dietary need: No pork"], AsShown);
        await panel.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
        await Assertions.Expect(panel).ToHaveCountAsync(0);
    }

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, name);
        var parentEmail = await TestAccounts.CreateAccountAsync(fixture, $"{name}-parent", Role.Parent, organisation.Id, organisation.CentreId);
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"{name}-director", Role.Director, organisation.Id, organisation.CentreId);
        var made = DateTimeOffset.UtcNow;
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = made,
        };
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-28)), CreatedAtUtc = made,
        };
        var (iris, theo) = (Child("Iris", "Novak"), Child("Theo", "Brandt"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(room, iris, theo);
        foreach (var (kind, what, severe) in new[] { (HealthAlertKind.DietaryNeed, "No pork", false), (HealthAlertKind.Allergy, "Peanuts", true), (HealthAlertKind.MedicalCondition, "Eczema", false) })
        {
            db.Add(new HealthAlert { Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = iris.Id, Kind = kind, Name = what, IsSevere = severe, CreatedAtUtc = made });
        }
        db.Add(new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = made,
        });
        await db.SaveChangesAsync();
        return new Place(organisation, iris.Id, theo.Id, directorEmail, parentEmail);
    }

    private static async Task AddAlertAsync(IPage page, string kind, string name)
    {
        await page.Locator("#alert-kind").SelectOptionAsync(new SelectOptionValue { Label = kind });
        await page.Locator("#alert-name").FillAsync(name);
        await page.GetByRole(AriaRole.Button, new() { Name = "Add alert" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("alert").Filter(new() { HasText = name })).ToHaveCountAsync(1);
    }

    /// <summary>The words of the PDF a link opens.</summary>
    private static async Task<string> TextOfAsync(IPage page, ILocator link)
    {
        var response = await page.Context.APIRequest.GetAsync(new Uri(new Uri(page.Url), (await link.GetAttributeAsync("href"))!).ToString());
        Assert.True(response.Ok, $"{response.Url}: {response.Status}");
        Assert.Equal("application/pdf", response.Headers["content-type"]);
        Assert.StartsWith("inline", response.Headers["content-disposition"], StringComparison.Ordinal);
        using var document = PdfDocument.Open(await response.BodyAsync());
        return string.Join(" ", document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
    }

    /// <summary>Read as it shows, with what stands on its own line apart.</summary>
    private static LocatorAssertionsToHaveTextOptions AsShown => new() { UseInnerText = true };

    private static Task IsReadyAsync(IPage page) => Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();

    private async Task<IPage> SignedInAsync(string email)
    {
        var page = await (await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true })).NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForLandingAsync();
        return page;
    }

    /// <summary>The room's tablet, unlocked by Grace.</summary>
    private async Task<IPage> UnlockedTabletAsync(Place place)
    {
        var page = await SignedInAsync(place.DirectorEmail);
        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Staff member").SelectOptionAsync(new SelectOptionValue { Label = $"Grace Mensah ({place.Organisation.CentreName})" });
        await page.GetByLabel("New PIN").FillAsync("2468");
        await page.GetByLabel("The same PIN again").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Set PIN" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("tablets-status")).ToHaveTextAsync("PIN set.");
        await page.GetByLabel("Tablet name").FillAsync("Busy Bees tablet");
        await page.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));

        await page.GetByLabel("Grace Mensah").CheckAsync();
        await page.GetByLabel("Your PIN").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet/home"));
        await IsReadyAsync(page);
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
