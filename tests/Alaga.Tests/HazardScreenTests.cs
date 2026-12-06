using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.5, task 5, in a real browser, in an organisation of its own: the director records
/// a hazard from Safety, sends the families the notice (before 2027, said to be required from
/// January 1, 2027), adds an update and marks it removed; it moves to the removed hazards.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class HazardScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheDirector_RecordsAHazard_TellsTheFamilies_AndMarksItRemoved()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Hazards");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "hazards-director", Role.Director, organisation.Id, organisation.CentreId);

        var page = await SignedInAsync(directorEmail);
        await page.GotoAsync(WebUrl("/app/safety"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var section = page.GetByTestId("safety-hazards");
        await Assertions.Expect(section.GetByTestId("safety-no-hazards")).ToHaveTextAsync("No hazards open.");

        var form = section.GetByTestId("safety-hazard-form");
        await form.GetByRole(AriaRole.Button, new() { Name = "Record the hazard" }).ClickAsync();
        await Assertions.Expect(form.GetByTestId("safety-hazard-problems")).ToContainTextAsync("Say where it is.");
        await form.GetByLabel("Where it is").FillAsync("Outdoor play space, north gate");
        await form.GetByLabel("What the hazard is").FillAsync("The latch doesn't close on its own.");
        await form.GetByLabel("What has been or will be done").FillAsync("A staff member stands at the gate; a new latch is ordered.");
        await form.GetByRole(AriaRole.Button, new() { Name = "Record the hazard" }).ClickAsync();

        await page.WaitForURLAsync(url => url.Contains("/app/safety/hazards/", StringComparison.Ordinal));
        await Assertions.Expect(page.GetByTestId("hazard-heading")).ToHaveTextAsync("Hazard: Outdoor play space, north gate");
        var families = page.GetByTestId("hazard-families");
        await Assertions.Expect(families.GetByLabel("Message to the families")).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("^We found a hazard at "));
        await families.GetByRole(AriaRole.Button, new() { Name = "Send to the families" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("hazard-status")).ToHaveTextAsync("The families were told, with 0 emails.");
        await Assertions.Expect(page.GetByTestId("hazard-notice")).ToContainTextAsync("The families were told on ");
        await Assertions.Expect(families.GetByRole(AriaRole.Button, new() { Name = "Send to the families" })).ToHaveCountAsync(0);

        var history = page.GetByTestId("hazard-history");
        await history.GetByLabel("What was done").FillAsync("Latch arrives Thursday.");
        await history.GetByRole(AriaRole.Button, new() { Name = "Add the update" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("hazard-status")).ToHaveTextAsync("Update added.");
        await history.GetByLabel("What was done").FillAsync("New self-closing latch fitted.");
        await history.GetByRole(AriaRole.Button, new() { Name = "Mark it removed" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("hazard-removed")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("hazard-step")).ToHaveCountAsync(3);
        await Assertions.Expect(history.GetByRole(AriaRole.Button, new() { Name = "Mark it removed" })).ToHaveCountAsync(0);

        await page.GetByRole(AriaRole.Link, new() { Name = "← Safety" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("safety-no-hazards")).ToBeVisibleAsync();
        await page.GetByTestId("safety-removed-hazards").Locator("summary").ClickAsync();
        await Assertions.Expect(page.GetByTestId("safety-removed-hazard")).ToContainTextAsync("Outdoor play space, north gate");

        await page.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(page.GetByText("Hazard recorded: Outdoor play space, north gate").First).ToBeVisibleAsync();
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
