using System.Globalization;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Planner;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.2, task 1, in a real browser, in an organisation of its own: the owner opens the
/// Planner, which shows next week for Busy Bees; is told what an activity needs; plans two for
/// Monday and one for Wednesday, with foundations; takes one off; and finds both in the audit log.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class PlannerScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheOwner_PlansNextWeek_AndTakesAnActivityOff()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Planner");
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            db.Rooms.Add(new Room
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees", AgeGroup = AgeGroup.Toddler,
                LicensedCapacity = 15, CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);
        var monday = PlannerRules.MondayOf(today).AddDays(7);
        var wednesday = monday.AddDays(2);

        var page = await SignedInAsync(organisation.OwnerEmail);
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.GetByRole(AriaRole.Navigation, new() { Name = "Main menu" }).GetByRole(AriaRole.Link, new() { Name = "Planner" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Planner");
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();

        var week = page.GetByTestId("planner-week");
        await Assertions.Expect(week.GetByTestId("planner-heading")).ToHaveTextAsync($"Busy Bees: Week of {Day(monday)}");
        await Assertions.Expect(week.GetByTestId("planner-day")).ToHaveCountAsync(5);
        await Assertions.Expect(week.GetByTestId("planner-nothing")).ToHaveCountAsync(5);

        var form = week.GetByTestId("planner-form");
        await form.GetByRole(AriaRole.Button, new() { Name = "Add to the plan" }).ClickAsync();
        await Assertions.Expect(form.GetByTestId("planner-problems")).ToHaveTextAsync("Choose the day.Give the activity a name.");

        await PlanAsync(form, monday, "Leaf rubbings", "With crayons on the patio", "Engagement", "Expression");
        await Assertions.Expect(week.GetByTestId("planner-status")).ToHaveTextAsync($"Planned Leaf rubbings for {Day(monday)}.");
        await PlanAsync(form, monday, "Music circle", null);
        await PlanAsync(form, wednesday, "Water table", null, "Well-being");

        var mondayColumn = week.GetByRole(AriaRole.Region, new() { Name = Day(monday) });
        await Assertions.Expect(mondayColumn.GetByTestId("planned-activity-title")).ToHaveTextAsync(["Leaf rubbings", "Music circle"]);
        var leaves = mondayColumn.GetByTestId("planned-activity").Filter(new() { HasText = "Leaf rubbings" });
        await Assertions.Expect(leaves.GetByTestId("planned-activity-foundation")).ToHaveTextAsync(["Engagement", "Expression"]);
        await Assertions.Expect(leaves.GetByTestId("planned-activity-description")).ToHaveTextAsync("With crayons on the patio");
        await Assertions.Expect(week.GetByRole(AriaRole.Region, new() { Name = Day(wednesday) }).GetByTestId("planned-activity-title")).ToHaveTextAsync("Water table");

        await mondayColumn.GetByRole(AriaRole.Button, new() { Name = "Take Music circle off the plan" }).ClickAsync();
        await Assertions.Expect(week.GetByTestId("planner-status")).ToHaveTextAsync("Took Music circle off the plan.");
        await Assertions.Expect(mondayColumn.GetByTestId("planned-activity-title")).ToHaveTextAsync(["Leaf rubbings"]);

        // The week after is empty; the week before this one can't be planned.
        await week.GetByRole(AriaRole.Button, new() { Name = "Week after →" }).ClickAsync();
        await Assertions.Expect(week.GetByTestId("planner-heading")).ToHaveTextAsync($"Busy Bees: Week of {Day(monday.AddDays(7))}");
        await Assertions.Expect(week.GetByTestId("planned-activity")).ToHaveCountAsync(0);
        await week.GetByRole(AriaRole.Button, new() { Name = "This week" }).ClickAsync();
        await week.GetByRole(AriaRole.Button, new() { Name = "← Week before" }).ClickAsync();
        await Assertions.Expect(week.Locator("#planner-day option")).ToHaveCountAsync(1);

        await page.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(page.GetByText("Activity planned: Leaf rubbings")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Activity taken off the plan: Music circle")).ToBeVisibleAsync();
    }

    private static string Day(DateOnly day) => day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture);

    private static async Task PlanAsync(ILocator form, DateOnly day, string title, string? description, params string[] foundations)
    {
        await form.Locator("#planner-day").SelectOptionAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await form.Locator("#planner-title").FillAsync(title);
        if (description is not null)
        {
            await form.Locator("#planner-description").FillAsync(description);
        }
        foreach (var foundation in foundations)
        {
            await form.GetByLabel(foundation).CheckAsync();
        }
        await form.GetByRole(AriaRole.Button, new() { Name = "Add to the plan" }).ClickAsync();
        await Assertions.Expect(form.Locator("#planner-title")).ToHaveValueAsync("");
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
