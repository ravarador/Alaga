using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.5, task 4, in a real browser, in an organisation of its own: the director opens
/// Safety, sees the month's fire drill is still to do, records one with how long it took and who
/// took part, and sees it in the log, the month marked done, and the audit log.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class DrillScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheDirector_RecordsAFireDrill_AndTheMonthIsDone()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Drills");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "drills-director", Role.Director, organisation.Id, organisation.CentreId);

        var page = await SignedInAsync(directorEmail);
        await page.GotoAsync(WebUrl("/app/safety"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var section = page.GetByTestId("safety-drills");
        await Assertions.Expect(section.GetByTestId("safety-drill-status").First).ToContainTextAsync("Fire drill: none yet in");
        await Assertions.Expect(section.GetByTestId("safety-no-drills")).ToHaveTextAsync("None recorded.");

        var form = section.GetByTestId("safety-drill-form");
        await form.GetByRole(AriaRole.Button, new() { Name = "Record it" }).ClickAsync();
        await Assertions.Expect(form.GetByTestId("safety-drill-problems")).ToHaveTextAsync("Choose what was held.");

        await form.GetByLabel("Drill or test").SelectOptionAsync(nameof(SafetyDrillKind.FireDrill));
        await form.GetByLabel("Minutes taken").FillAsync("2");
        await form.GetByLabel("Seconds taken").FillAsync("35");
        await form.GetByLabel("Children who took part").FillAsync("24");
        await form.GetByLabel("Staff who took part").FillAsync("5");
        await form.GetByLabel("Drill notes").FillAsync("Busy Bees slow on the stairs.");
        await form.GetByRole(AriaRole.Button, new() { Name = "Record it" }).ClickAsync();

        await Assertions.Expect(form.GetByTestId("safety-drill-saved")).ToHaveTextAsync("Recorded: Fire drill.");
        await Assertions.Expect(form.GetByTestId("safety-drill-problems")).ToHaveCountAsync(0);
        await Assertions.Expect(section.GetByTestId("safety-drill-status").First).ToContainTextAsync("Fire drill: done this month");
        var row = section.GetByTestId("safety-drill-row");
        await Assertions.Expect(row).ToHaveCountAsync(1);
        await Assertions.Expect(row).ToContainTextAsync("Fire drill");
        await Assertions.Expect(row).ToContainTextAsync("2 min 35 s");
        await Assertions.Expect(row).ToContainTextAsync("Busy Bees slow on the stairs.");
        await Assertions.Expect(row).ToContainTextAsync("Test drills-director");

        await page.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(page.GetByText("Drill recorded: Fire drill").First).ToBeVisibleAsync();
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
