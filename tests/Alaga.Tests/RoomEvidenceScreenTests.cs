using System.Globalization;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.1, task 4, in a real browser, in an organisation of its own: the owner finds
/// Observations in the menu and sees Busy Bees' evidence report for this month: the count per
/// foundation, and Ben, who has no observation yet. Last month, everyone in Busy Bees has one; in
/// Little Explorers, Eve has none.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class RoomEvidenceScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheOwner_SeesEachFoundationsCount_AndTheChildrenWithNone()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Evidence");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var lastMonth = thisMonth.AddMonths(-1);
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var now = DateTimeOffset.UtcNow;
            Room NewRoom(string name) => new()
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = name, AgeGroup = AgeGroup.Toddler,
                LicensedCapacity = 15, CreatedAtUtc = now,
            };
            var (bees, explorers) = (NewRoom("Busy Bees"), NewRoom("Little Explorers"));
            Child NewChild(string first, Room room) => new()
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id, FirstName = first, LastName = "Lind",
                DateOfBirth = today.AddMonths(-24), CreatedAtUtc = now,
            };
            var (ava, ben, eve) = (NewChild("Ava", bees), NewChild("Ben", bees), NewChild("Eve", explorers));
            Observation Of(DateOnly day, LearningFoundation foundations, params Child[] children)
            {
                var observation = new Observation
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, ObservedOn = day, Text = "Seen",
                    Foundations = foundations, RecordedAtUtc = now, RecordedByName = "Test educator",
                };
                observation.Children.AddRange(children.Select(c => new ObservationChild { Id = Guid.NewGuid(), OrganisationId = organisation.Id, ObservationId = observation.Id, ChildId = c.Id }));
                return observation;
            }
            db.AddRange(bees, explorers, ava, ben, eve,
                Of(today, LearningFoundation.Belonging | LearningFoundation.Expression, ava),
                Of(lastMonth, LearningFoundation.Engagement, ava, ben));
            await db.SaveChangesAsync();
        }

        var page = await SignedInAsync(organisation.OwnerEmail);
        // Once the home page has started, the menu's link opens the report.
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.GetByRole(AriaRole.Navigation, new() { Name = "Main menu" }).GetByRole(AriaRole.Link, new() { Name = "Observations" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Observations");
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();

        var report = page.GetByTestId("evidence-report");
        await Assertions.Expect(report.GetByTestId("evidence-heading")).ToHaveTextAsync($"Busy Bees, {Month(thisMonth)}");
        await Assertions.Expect(report.GetByTestId("evidence-total")).ToHaveTextAsync("1 observation of 2 children in Busy Bees.");
        await Assertions.Expect(report.GetByTestId("evidence-foundation")).ToHaveTextAsync(["Belonging 1", "Well-being 0", "Engagement 0", "Expression 1"]);
        await Assertions.Expect(report.GetByTestId("evidence-with-none")).ToHaveTextAsync("No observation yet: Ben Lind.");
        await Assertions.Expect(report.GetByTestId("evidence-child")).ToHaveTextAsync(["Ava Lind 1 observation", "Ben Lind 0 observations"]);
        // This month is the latest there is.
        await Assertions.Expect(report.GetByRole(AriaRole.Button, new() { Name = $"{Month(thisMonth.AddMonths(1))} →" })).ToHaveCountAsync(0);

        await report.GetByRole(AriaRole.Button, new() { Name = $"← {Month(lastMonth)}" }).ClickAsync();
        await Assertions.Expect(report.GetByTestId("evidence-heading")).ToHaveTextAsync($"Busy Bees, {Month(lastMonth)}");
        await Assertions.Expect(report.GetByTestId("evidence-all-observed")).ToHaveTextAsync($"Every child in Busy Bees has at least one observation in {Month(lastMonth)}.");
        await Assertions.Expect(report.GetByTestId("evidence-foundation")).ToHaveTextAsync(["Belonging 0", "Well-being 0", "Engagement 1", "Expression 0"]);

        await page.Locator("#evidence-room").SelectOptionAsync(new SelectOptionValue { Label = $"{organisation.CentreName} · Little Explorers" });
        await Assertions.Expect(report.GetByTestId("evidence-heading")).ToHaveTextAsync($"Little Explorers, {Month(lastMonth)}");
        await Assertions.Expect(report.GetByTestId("evidence-with-none")).ToHaveTextAsync("No observation yet: Eve Lind.");
    }

    private static string Month(DateOnly day) => day.ToString("MMMM yyyy", CultureInfo.InvariantCulture);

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
