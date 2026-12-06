using System.Globalization;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.3, task 3, in a real browser: the owner opens Nora's page at North, plans a move to
/// East for next week and cancels it, then moves her today into East's Cubs room: the page shows
/// East and the room at once, with the move in her history, and the audit log names it. North's
/// director no longer finds her.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ChildMoveScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheOwner_PlansAMove_CancelsIt_ThenMovesNoraToday()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, $"Moving{suffix}");
        var (north, east) = (organisation.CentreName, $"East {suffix}");
        var noraId = Guid.NewGuid();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(organisation.Id)))
        {
            var now = DateTimeOffset.UtcNow;
            var eastId = Guid.NewGuid();
            var owls = new Room
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Owls",
                AgeGroup = AgeGroup.Preschool, LicensedCapacity = 16, CreatedAtUtc = now,
            };
            db.Centres.Add(new Centre { Id = eastId, OrganisationId = organisation.Id, Name = east, CreatedAtUtc = now });
            db.Rooms.AddRange(owls, new Room
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = eastId, Name = "Cubs",
                AgeGroup = AgeGroup.Preschool, LicensedCapacity = 16, CreatedAtUtc = now,
            });
            db.Children.Add(new Child
            {
                Id = noraId, OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = owls.Id,
                FirstName = "Nora", LastName = "Move", DateOfBirth = new DateOnly(2023, 3, 1), CreatedAtUtc = now,
            });
            await db.SaveChangesAsync();
        }
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"moving-director-{suffix}", Role.Director, organisation.Id, organisation.CentreId);

        var owner = await SignedInAsync(organisation.OwnerEmail);
        await owner.GotoAsync(WebUrl($"/app/children/{noraId}"));
        await Assertions.Expect(owner.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var section = owner.GetByTestId("child-move");
        await Assertions.Expect(section.GetByTestId("move-none")).ToHaveTextAsync($"Nora Move has always been at {north}.");
        var form = section.GetByTestId("move-form");
        await Assertions.Expect(form.GetByLabel("First day there")).ToHaveValueAsync(today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        // A move for next week waits for its day; it can be cancelled.
        await form.GetByRole(AriaRole.Button, new() { Name = "Plan the move" }).ClickAsync();
        await Assertions.Expect(form.GetByTestId("move-problems")).ToContainTextAsync("Choose the centre the child moves to.");
        await form.GetByLabel("New centre").SelectOptionAsync(new SelectOptionValue { Label = east });
        // East has one room, so it is chosen.
        await Assertions.Expect(form.GetByLabel("Room there").Locator("option:checked")).ToHaveTextAsync("Cubs");
        var nextWeek = today.AddDays(7);
        await form.GetByLabel("First day there").FillAsync(nextWeek.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await form.GetByRole(AriaRole.Button, new() { Name = "Plan the move" }).ClickAsync();
        await Assertions.Expect(section.GetByTestId("move-status")).ToHaveTextAsync($"Planned the move to {east} on {Day(nextWeek)}.");
        await Assertions.Expect(section.GetByTestId("move-pending")).ToContainTextAsync($"Moving from {north} to {east} (Cubs) on {Day(nextWeek)}. Planned by");
        await Assertions.Expect(owner.GetByTestId("child-centre")).ToHaveTextAsync(north);
        await section.GetByRole(AriaRole.Button, new() { Name = "Cancel the move" }).ClickAsync();
        await Assertions.Expect(section.GetByTestId("move-status")).ToHaveTextAsync("Cancelled the move.");
        await Assertions.Expect(section.GetByTestId("move-history")).ToContainTextAsync($"Move from {north} to {east} on {Day(nextWeek)} cancelled by");

        // A move for today happens at once.
        await form.GetByLabel("New centre").SelectOptionAsync(new SelectOptionValue { Label = east });
        await form.GetByRole(AriaRole.Button, new() { Name = "Plan the move" }).ClickAsync();
        await Assertions.Expect(section.GetByTestId("move-status")).ToHaveTextAsync($"Moved to {east}.");
        await Assertions.Expect(owner.GetByTestId("child-centre")).ToHaveTextAsync(east);
        await Assertions.Expect(owner.GetByTestId("child-room")).ToHaveTextAsync("Cubs");
        await Assertions.Expect(section.GetByTestId("move-history").Locator("li").First).ToHaveTextAsync($"Moved from {north} to {east} (Cubs) on {Day(today)}.");

        await owner.GotoAsync(WebUrl("/app/audit"));
        // The move planned for next week, its cancelling, and today's move.
        await Assertions.Expect(owner.GetByText("Move to another centre planned: Nora Move").First).ToBeVisibleAsync();
        await Assertions.Expect(owner.GetByText("Move to another centre cancelled: Nora Move").First).ToBeVisibleAsync();
        await Assertions.Expect(owner.GetByText("Moved to another centre: Nora Move").First).ToBeVisibleAsync();

        // North's director no longer finds Nora (the database tests cover what they see before).
        var director = await SignedInAsync(directorEmail);
        await director.GotoAsync(WebUrl($"/app/children/{noraId}"));
        await Assertions.Expect(director.GetByTestId("child-not-found")).ToBeVisibleAsync();
    }

    private static string Day(DateOnly day) => day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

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
