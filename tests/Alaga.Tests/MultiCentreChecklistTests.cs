using System.Globalization;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.3, task 4: the build plan's 4.3 checklist, in a real browser, on the demo data.
/// "A regional manager sees only their 2 assigned centres": regional@demo sees Sunrise Main
/// Street and Sunrise Lakeshore, not Sunrise Hillside, on the home page, Centres and Children.
/// "The organisation dashboard compares enrollment, ratio compliance and balances across
/// centres": the owner's Centres page has all three, side by side. "A child moves between
/// centres with their history": the owner moves a child from Main Street to Lakeshore, and the
/// regional manager finds them at Lakeshore with the move on their page.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class MultiCentreChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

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
    public async Task TheDemo_WalksThroughThe43Checklist()
    {
        var (main, lakeshore, hillside) = (DemoData.CentreName, DemoData.Lakeshore.Name, DemoData.Hillside.Name);

        // 1. The regional manager sees only their two centres.
        var regional = await SignedInAsync(DemoData.RegionalManager.Email);
        await Assertions.Expect(regional.GetByTestId("centres").Locator("li")).ToHaveTextAsync([lakeshore, main]);
        await regional.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Centres", Exact = true }).ClickAsync();
        await regional.WaitForURLAsync(WebUrl("/app/overview"));
        await Assertions.Expect(regional.GetByTestId("overview-name")).ToHaveTextAsync([lakeshore, main]);
        await regional.GotoAsync(WebUrl("/app/children"));
        await Assertions.Expect(regional.GetByTestId("child-link").Filter(new() { HasText = "Hana Kim" })).ToBeVisibleAsync();
        await Assertions.Expect(regional.GetByTestId("child-link").Filter(new() { HasText = "Maya Santos" })).ToBeVisibleAsync();
        await Assertions.Expect(regional.Locator("main")).Not.ToContainTextAsync(hillside);
        await Assertions.Expect(regional.Locator("main")).Not.ToContainTextAsync("Mia Dubois");

        // 2. The owner's dashboard compares all three centres.
        var owner = await SignedInAsync("owner@demo.alaga.test");
        await owner.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Centres", Exact = true }).ClickAsync();
        await owner.WaitForURLAsync(WebUrl("/app/overview"));
        var rows = owner.GetByTestId("overview-centre");
        await Assertions.Expect(rows.GetByTestId("overview-name")).ToHaveTextAsync([hillside, lakeshore, main]);
        await Assertions.Expect(rows.Filter(new() { HasText = hillside }).GetByTestId("overview-enrollment")).ToHaveTextAsync("1 of 10 places (10%)");
        await Assertions.Expect(rows.GetByTestId("overview-ratio")).ToHaveCountAsync(3);
        await Assertions.Expect(rows.GetByTestId("overview-balance")).ToHaveTextAsync(["With invoicing", "With invoicing", "With invoicing"]);

        // 3. A child moves from Main Street to Lakeshore with their history.
        var theoId = Guid.NewGuid();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(DemoData.OrganisationId)))
        {
            db.Children.Add(new Child
            {
                Id = theoId, OrganisationId = DemoData.OrganisationId, CentreId = DemoData.CentreId, RoomId = DemoData.PreschoolRoom.Id,
                FirstName = "Theo", LastName = "Checklist", DateOfBirth = today.AddMonths(-45), StartDate = today.AddMonths(-3), CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        await owner.GotoAsync(WebUrl($"/app/children/{theoId}"));
        await Assertions.Expect(owner.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var form = owner.GetByTestId("move-form");
        await form.GetByLabel("New centre").SelectOptionAsync(new SelectOptionValue { Label = lakeshore });
        await Assertions.Expect(form.GetByLabel("Room there").Locator("option:checked")).ToHaveTextAsync(DemoData.LakeshoreRoom.Name);
        await form.GetByRole(AriaRole.Button, new() { Name = "Plan the move" }).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("move-status")).ToHaveTextAsync($"Moved to {lakeshore}.");
        await Assertions.Expect(owner.GetByTestId("child-centre")).ToHaveTextAsync(lakeshore);

        await regional.GotoAsync(WebUrl("/app/children"));
        var lakeshoreChildren = regional.GetByTestId("centre-children").Filter(new() { Has = regional.GetByRole(AriaRole.Heading, new() { Name = lakeshore }) });
        await Assertions.Expect(lakeshoreChildren.GetByTestId("child-link").Filter(new() { HasText = "Theo Checklist" })).ToBeVisibleAsync();
        await regional.GotoAsync(WebUrl($"/app/children/{theoId}"));
        await Assertions.Expect(regional.GetByTestId("move-history")).ToHaveTextAsync(
            $"Moved from {main} to {lakeshore} ({DemoData.LakeshoreRoom.Name}) on {today.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)}.");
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
        // Right after signing in, a click can land before the page is ready (as in StaffScreenTests).
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
