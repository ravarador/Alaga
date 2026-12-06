using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.3, task 2, in a real browser: an owner opens Centres from the menu and sees each of
/// their three centres side by side, with enrollment, ratios, staff checks and records to follow
/// up; a centre's records link to its inspection dashboard. A regional manager for two of the
/// centres sees those two, and a director has no Centres page.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OrganisationDashboardScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheOwner_ComparesTheirCentres_AndARegionalManagerSeesTheirTwo()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, $"Overview{suffix}");
        var now = DateTimeOffset.UtcNow;
        var (east, west) = ($"East {suffix}", $"West {suffix}");
        var eastId = Guid.NewGuid();
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(organisation.Id)))
        {
            db.Centres.AddRange(
                new Centre { Id = eastId, OrganisationId = organisation.Id, Name = east, CreatedAtUtc = now },
                new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = west, CreatedAtUtc = now });
            var room = new Room
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = eastId, Name = "Cubs",
                AgeGroup = AgeGroup.Toddler, LicensedCapacity = 10, CreatedAtUtc = now,
            };
            db.Rooms.Add(room);
            db.Children.Add(new Child
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = eastId, RoomId = room.Id,
                FirstName = "Ethan", LastName = "Overview", DateOfBirth = new DateOnly(2024, 6, 1), CreatedAtUtc = now,
            });
            await db.SaveChangesAsync();
        }

        var owner = await SignedInAsync(organisation.OwnerEmail);
        await owner.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Centres", Exact = true }).ClickAsync();
        await owner.WaitForURLAsync(WebUrl("/app/overview"));
        var rows = owner.GetByTestId("overview-centre");
        await Assertions.Expect(rows.GetByTestId("overview-name")).ToHaveTextAsync([east, organisation.CentreName, west]);
        var eastRow = rows.Filter(new() { HasText = east });
        await Assertions.Expect(eastRow.GetByTestId("overview-enrollment")).ToHaveTextAsync("1 of 10 places (10%)");
        await Assertions.Expect(eastRow.GetByTestId("overview-ratio")).ToHaveTextAsync("No children checked in yet");
        await Assertions.Expect(eastRow.GetByTestId("overview-staff-checks")).ToHaveTextAsync("0");
        await Assertions.Expect(rows.Filter(new() { HasText = west }).GetByTestId("overview-enrollment")).ToHaveTextAsync("0 enrolled, no rooms yet");
        await Assertions.Expect(eastRow.GetByTestId("overview-balance")).ToHaveTextAsync("With invoicing");

        // Ethan has no immunization record, so East has records to follow up, linked to its inspection dashboard.
        await eastRow.GetByTestId("overview-gaps").GetByRole(AriaRole.Link).ClickAsync();
        await owner.WaitForURLAsync(WebUrl($"/app/inspection?centre={eastId}"));
        await Assertions.Expect(owner.GetByLabel("Centre").First).ToHaveValueAsync(eastId.ToString());
        await Assertions.Expect(owner.Locator("main")).ToContainTextAsync("Ethan Overview");

        // A regional manager for the first centre and East sees those two.
        var managerEmail = await TestAccounts.CreateAccountAsync(fixture, $"overview-regional-{suffix}", Role.RegionalManager, organisation.Id, organisation.CentreId);
        await TestAccounts.AddRoleAsync(fixture, managerEmail, Role.RegionalManager, organisation.Id, eastId);
        var manager = await SignedInAsync(managerEmail);
        await manager.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Centres", Exact = true }).ClickAsync();
        await manager.WaitForURLAsync(WebUrl("/app/overview"));
        await Assertions.Expect(manager.GetByTestId("overview-name")).ToHaveTextAsync([east, organisation.CentreName]);

        // A director has no Centres page.
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"overview-director-{suffix}", Role.Director, organisation.Id, eastId);
        var director = await SignedInAsync(directorEmail);
        await Assertions.Expect(director.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Centres", Exact = true })).ToHaveCountAsync(0);
        await director.GotoAsync(WebUrl("/app/overview"));
        await Assertions.Expect(director.GetByTestId("overview")).ToHaveCountAsync(0);
        await Assertions.Expect(director.Locator("body")).Not.ToContainTextAsync(west);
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
