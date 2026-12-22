using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.1, task 2, in a real browser: a new organisation's owner follows the home page's
/// prompt into the setup wizard, saves the first centre with its hours, adds its rooms (a room
/// over the maximum group is warned about), and sees each step ticked; the wizard sends them to
/// Staff, People and the import for the rest. The demo's owner, whose centre is set up, gets no prompt.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class GetStartedScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string Password = "Wizard-Test-2026";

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

    /// <summary>A new organisation with only its owner, as sign-up leaves it. Returns the owner's email.</summary>
    private async Task<string> NewOrganisationAsync(string name)
    {
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        var now = DateTimeOffset.UtcNow;
        var owner = new AlagaUser
        {
            UserName = $"wizard-{Guid.NewGuid():N}@test.alaga.test", DisplayName = "Priya Shah", EmailConfirmed = true, CreatedAtUtc = now,
        };
        owner.Email = owner.UserName;
        Assert.True((await users.CreateAsync(owner, Password)).Succeeded);
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Add(organisation);
        db.Add(new RoleAssignment { UserId = owner.Id, Role = Role.Owner, OrganisationId = organisation.Id, CreatedAtUtc = now });
        await db.SaveChangesAsync();
        return owner.Email;
    }

    [Fact]
    public async Task TheOwner_SetsUpTheFirstCentre_AndItsRooms_StepByStep()
    {
        var organisation = $"Wizard {Guid.NewGuid().ToString("N")[..6]}";
        var page = await SignedInAsync(await NewOrganisationAsync(organisation), Password);

        await Assertions.Expect(page.GetByTestId("home-get-started")).ToContainTextAsync("0 of 5 steps done");
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.GetByRole(AriaRole.Link, new() { Name = "Continue setting up" }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/get-started"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var centreStep = Step(page, "centre");
        await Assertions.Expect(centreStep).ToHaveClassAsync("next");

        // Hours that end before they start are refused, and no centre is made.
        await page.GetByLabel("Centre name").FillAsync("Maple Grove");
        await page.GetByLabel("Province").SelectOptionAsync(new SelectOptionValue { Label = "Ontario" });
        await page.GetByLabel("Closes").FillAsync("06:00");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save the centre" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("get-started-error")).ToHaveTextAsync("The closing time must be later the same day than the opening time.");
        await Assertions.Expect(page.GetByLabel("Centre name")).ToBeVisibleAsync();

        await page.GetByLabel("Closes").FillAsync("18:00");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save the centre" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("get-started-status")).ToHaveTextAsync("Saved Maple Grove. Next, its rooms.");
        await Assertions.Expect(centreStep).ToHaveClassAsync("done");
        await Assertions.Expect(page.GetByTestId("get-started-centre")).ToHaveTextAsync("Maple Grove: 7:00 AM to 6:00 PM, Eastern time.");
        await Assertions.Expect(Step(page, "rooms")).ToHaveClassAsync("next");
        await Assertions.Expect(page.GetByTestId("get-started-done")).ToHaveTextAsync("1 of 5 steps done.");

        await page.GetByLabel("Room name").FillAsync("Little Sprouts");
        await page.GetByLabel("Age group").SelectOptionAsync("Infant");
        await page.GetByLabel("Licensed capacity").FillAsync("10");
        await page.GetByLabel(new System.Text.RegularExpressions.Regex("^Check each sleeping child every")).FillAsync("15");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add the room" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("get-started-status")).ToHaveTextAsync("Added Little Sprouts. Add the next room, or go on to the staff.");
        await Assertions.Expect(page.GetByTestId("get-started-done")).ToHaveTextAsync("2 of 5 steps done.");
        await Assertions.Expect(Step(page, "staff")).ToHaveClassAsync("next");

        // A second room, licensed for more than the preschool group's maximum, is added with a warning.
        await page.GetByLabel("Room name").FillAsync("Big Explorers");
        await page.GetByLabel("Age group").SelectOptionAsync("Preschool");
        await page.GetByLabel("Licensed capacity").FillAsync("30");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add the room" }).ClickAsync();
        var rooms = page.GetByTestId("get-started-room");
        await Assertions.Expect(rooms).ToHaveCountAsync(2);
        await Assertions.Expect(rooms.Filter(new() { HasText = "Little Sprouts" })).ToContainTextAsync("Little Sprouts: infant, licensed for 10, sleep checks every 15 minutes");
        await Assertions.Expect(rooms.Filter(new() { HasText = "Big Explorers" }).GetByTestId("get-started-room-warning")).ToBeVisibleAsync();

        // The rest is done on its own pages, which the wizard links to.
        await Assertions.Expect(Step(page, "staff").GetByRole(AriaRole.Link, new() { Name = "Open Staff" })).ToHaveAttributeAsync("href", "/app/staff");
        await Assertions.Expect(Step(page, "team").GetByRole(AriaRole.Link, new() { Name = "Open People" })).ToHaveAttributeAsync("href", "/app/people");
        await Step(page, "children").GetByRole(AriaRole.Link, new() { Name = "Import children" }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/children/import"));

        await page.GotoAsync(WebUrl("/app"));
        await Assertions.Expect(page.GetByTestId("home-get-started")).ToContainTextAsync($"Finish setting up {organisation}: 2 of 5 steps done.");
    }

    [Fact]
    public async Task TheDemosOwner_IsSetUp_AndGetsNoPrompt()
    {
        var page = await SignedInAsync("owner@demo.alaga.test", DemoData.Password);
        // The credential alerts load last, so once they show the page has all it reads.
        await Assertions.Expect(page.GetByTestId("home-credential-alerts")).ToBeVisibleAsync();
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await Assertions.Expect(page.GetByTestId("home-credential-alerts")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("home-get-started")).ToHaveCountAsync(0);
        await page.GotoAsync(WebUrl("/app/get-started"));
        await Assertions.Expect(page.GetByTestId("get-started-all-done")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("get-started-done")).ToHaveTextAsync("5 of 5 steps done.");
    }

    private static ILocator Step(IPage page, string step) => page.Locator($"[data-testid=get-started-step][data-step={step}]");

    private async Task<IPage> SignedInAsync(string email, string password)
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
