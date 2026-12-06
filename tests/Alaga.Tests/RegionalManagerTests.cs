using System.Net.Http.Json;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.3, task 1, in a real browser: an owner of an organisation with three centres invites
/// a regional manager for two of them, with one email naming both; the regional manager accepts
/// and sees only those two centres, on every page that lists centres and in the audit log, and the
/// third centre's child is not there for them. They can invite a director to their own centres only.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class RegionalManagerTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string ChosenPassword = "Regional-Test-2026";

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

    private sealed record Region(TestOrganisation Organisation, string North, string East, string West, Guid WestChildId);

    /// <summary>An organisation with three centres (its first renamed North), a room and a child in each.</summary>
    private async Task<Region> RegionAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, $"Region{suffix}");
        var names = (North: $"North {suffix}", East: $"East {suffix}", West: $"West {suffix}");
        var now = DateTimeOffset.UtcNow;
        var westChild = Guid.NewGuid();
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var north = await db.Centres.SingleAsync(c => c.Id == organisation.CentreId);
        north.Name = names.North;
        var east = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = names.East, CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = names.West, CreatedAtUtc = now };
        db.Centres.AddRange(east, west);
        foreach (var (centre, child, childId) in new[] { (north, "Nora", Guid.NewGuid()), (east, "Ethan", Guid.NewGuid()), (west, "Wren", westChild) })
        {
            var room = new Room
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = $"{child}'s room",
                AgeGroup = AgeGroup.Preschool, LicensedCapacity = 16, CreatedAtUtc = now,
            };
            db.Rooms.Add(room);
            db.Children.Add(new Child
            {
                Id = childId, OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
                FirstName = child, LastName = "Region", DateOfBirth = new DateOnly(2023, 3, 1), CreatedAtUtc = now,
            });
        }
        await db.SaveChangesAsync();
        return new Region(organisation, names.North, names.East, names.West, westChild);
    }

    [Fact]
    public async Task ARegionalManager_SeesOnlyTheirTwoCentres()
    {
        var region = await RegionAsync();
        var managerEmail = $"regional-{Guid.NewGuid():N}@test.alaga.test";

        // The owner invites them for North and East: two roles, one email naming both.
        var owner = await SignedInAsync(region.Organisation.OwnerEmail, DemoData.Password);
        await owner.GotoAsync(WebUrl("/app/people"));
        await Assertions.Expect(owner.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await owner.GetByLabel("Name").FillAsync("Rosa Regional");
        await owner.GetByLabel("Email").FillAsync(managerEmail);
        await owner.GetByLabel("Role").SelectOptionAsync(new SelectOptionValue { Label = "Regional manager" });
        await owner.GetByRole(AriaRole.Button, new() { Name = "Send invitation" }).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("invite-error")).ToHaveTextAsync("Choose the centres this regional manager looks after.");
        await owner.GetByTestId("invite-centres").GetByLabel(region.North).CheckAsync();
        await owner.GetByTestId("invite-centres").GetByLabel(region.East).CheckAsync();
        await owner.GetByRole(AriaRole.Button, new() { Name = "Send invitation" }).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("invite-result")).ToHaveTextAsync($"Invitation sent to {managerEmail}.");
        var rows = owner.GetByTestId("people").Locator("tr").Filter(new() { HasText = managerEmail });
        await Assertions.Expect(rows).ToHaveCountAsync(2);
        await Assertions.Expect(rows.Filter(new() { HasText = region.North })).ToContainTextAsync("Regional manager");
        await Assertions.Expect(rows.Filter(new() { HasText = region.East })).ToContainTextAsync("Invited");

        var email = await EmailAsync(managerEmail);
        Assert.Contains($"as regional manager for {region.East} and {region.North}.", email.Body, StringComparison.Ordinal);

        // They accept, and see North and East only.
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var manager = await context.NewPageAsync();
        await manager.GotoAsync(email.Link!);
        await manager.GetByLabel("Password", new() { Exact = true }).FillAsync(ChosenPassword);
        await manager.GetByLabel("Type it again").FillAsync(ChosenPassword);
        await manager.GetByRole(AriaRole.Button, new() { Name = "Choose password and sign in" }).ClickAsync();
        await manager.WaitForURLAsync(WebUrl("/app"));
        await Assertions.Expect(manager.GetByTestId("centres").Locator("li")).ToHaveTextAsync([region.East, region.North]);

        await manager.GotoAsync(WebUrl("/app/children"));
        await Assertions.Expect(manager.GetByTestId("child-link")).ToHaveTextAsync(["Ethan Region", "Nora Region"]);
        await manager.GotoAsync(WebUrl($"/app/children/{region.WestChildId}"));
        await Assertions.Expect(manager.GetByTestId("child-not-found")).ToBeVisibleAsync();

        await manager.GotoAsync(WebUrl("/app/rooms"));
        await Assertions.Expect(manager.GetByText("Wren's room")).ToHaveCountAsync(0);
        await Assertions.Expect(manager.GetByText("Nora's room")).ToBeVisibleAsync();
        await Assertions.Expect(manager.GetByText("Ethan's room")).ToBeVisibleAsync();

        await manager.GotoAsync(WebUrl("/app/inspection"));
        await Assertions.Expect(manager.GetByLabel("Centre").First.Locator("option")).ToHaveTextAsync([region.East, region.North]);

        // Every page that offers a choice of centre offers only theirs.
        foreach (var path in new[] { "/app/observations", "/app/planner", "/app/staff", "/app/schedule", "/app/safety", "/app/tablets", "/app/menus", "/app/reports", "/app/announcements", "/app/enrollment", "/app/documents" })
        {
            await manager.GotoAsync(WebUrl(path));
            await manager.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await Assertions.Expect(manager.Locator("main"), path).ToContainTextAsync(region.North);
            await Assertions.Expect(manager.Locator("main"), path).Not.ToContainTextAsync(region.West, new() { Timeout = 2000 });
        }

        // The audit log shows North's and East's changes, not West's.
        await manager.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(manager.GetByTestId("audit-log")).ToBeVisibleAsync();
        await Assertions.Expect(manager.GetByTestId("audit-log")).Not.ToContainTextAsync("Wren");

        // They invite a director to their own centres, not to West.
        await manager.GotoAsync(WebUrl("/app/people"));
        await Assertions.Expect(manager.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        Assert.Equal(["Educator", "Parent", "Director"], await manager.GetByLabel("Role").Locator("option").AllTextContentsAsync());
        await manager.GetByLabel("Role").SelectOptionAsync(new SelectOptionValue { Label = "Director" });
        Assert.Equal(["Choose a centre", region.East, region.North], await manager.GetByLabel("Centre").Locator("option").AllTextContentsAsync());
        await context.DisposeAsync();

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(region.Organisation.Id));
        var roles = await db.RoleAssignments.Where(r => r.User.Email == managerEmail).Select(r => new { r.Role, r.Centre!.Name }).ToListAsync();
        Assert.Equal([region.East, region.North], roles.Select(r => r.Name).Order());
        Assert.All(roles, r => Assert.Equal(Role.RegionalManager, r.Role));
    }

    private sealed record OutboxMessage(string To, string Subject, string Body, string? Link);

    private async Task<OutboxMessage> EmailAsync(string to)
    {
        using var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        var emails = await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
        return Assert.Single(emails, m => m.To == to);
    }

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
