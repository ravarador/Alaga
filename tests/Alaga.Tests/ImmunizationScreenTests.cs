using System.Globalization;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.6, task 3, in a real browser, in an organisation of its own: a child with no
/// immunization record is flagged on the children list; the owner records one whose update is
/// overdue, and the flag says so; recording the updated record, with the suggested due day, clears
/// it, keeps both in the child's history and shows in the audit log.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ImmunizationScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task AnOverdueRecord_IsFlagged_UntilTheUpdatedOneIsRecorded()
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Shots");
        var childId = Guid.NewGuid();
        var born = today.AddMonths(-20);
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var room = new Room
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees", AgeGroup = AgeGroup.Toddler,
                LicensedCapacity = 15, CreatedAtUtc = DateTimeOffset.UtcNow,
            };
            db.AddRange(room, new Child
            {
                Id = childId, OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id, FirstName = "Ava", LastName = "Lind",
                DateOfBirth = born, CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var page = await SignedInAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/children");
        await Assertions.Expect(page.GetByTestId("immunization-summary")).ToContainTextAsync("1 child needs an immunization record or exemption now");
        await Assertions.Expect(page.GetByTestId("child").Filter(new() { HasText = "Ava Lind" }).GetByTestId("immunization-flag")).ToHaveTextAsync("No immunization record");

        await OpenAsync(page, $"/app/children/{childId}");
        var section = page.GetByTestId("child-immunization");
        await Assertions.Expect(section.GetByTestId("immunization-state")).ToHaveTextAsync(
            "No immunization record or exemption on file. O. Reg. 137/15, s. 35 asks for one before a child starts.");

        // A record received 200 days ago, whose update was due yesterday.
        await section.Locator("#immunization-received").FillAsync(Iso(today.AddDays(-200)));
        await section.Locator("#immunization-due").FillAsync(Iso(today.AddDays(-1)));
        await section.Locator("#immunization-note").FillAsync("Yellow card");
        await section.GetByRole(AriaRole.Button, new() { Name = "Record it" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-status")).ToHaveTextAsync("Recorded: immunization record.");
        await Assertions.Expect(section.GetByTestId("immunization-state")).ToHaveTextAsync(
            $"Updated immunization record overdue since {Long(today.AddDays(-1))}: ask the family for it. Last record received {Long(today.AddDays(-200))}.");
        await Assertions.Expect(section.GetByTestId("immunization-state")).ToHaveClassAsync("immunization-alert");

        await OpenAsync(page, "/app/children");
        await Assertions.Expect(page.GetByTestId("child").Filter(new() { HasText = "Ava Lind" }).GetByTestId("immunization-flag")).ToHaveTextAsync("Immunization record overdue");

        // The updated record arrives today; the suggested due day is the next routine visit.
        await OpenAsync(page, $"/app/children/{childId}");
        section = page.GetByTestId("child-immunization");
        await section.Locator("#immunization-received").FillAsync(Iso(today));
        var suggested = new[] { 2, 4, 6, 12, 18, 48 }.Select(months => born.AddMonths(months)).First(day => day > today);
        await section.GetByTestId("immunization-suggest").ClickAsync();
        await Assertions.Expect(section.Locator("#immunization-due")).ToHaveValueAsync(Iso(suggested));
        await section.GetByRole(AriaRole.Button, new() { Name = "Record it" }).ClickAsync();
        await Assertions.Expect(section.GetByTestId("immunization-state")).ToHaveTextAsync(
            suggested.DayNumber - today.DayNumber <= 30
                ? $"Updated immunization record due {Long(suggested)}. Last record received {Long(today)}."
                : $"Immunization record received {Long(today)}. Updated record due {Long(suggested)}.");
        await Assertions.Expect(section.GetByTestId("immunization-history").Locator("li")).ToHaveCountAsync(2);

        await OpenAsync(page, "/app/children");
        await Assertions.Expect(page.GetByTestId("child").Filter(new() { HasText = "Ava Lind" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("immunization-summary")).ToHaveCountAsync(0);

        await page.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(page.GetByText("Immunization recorded: Ava Lind").First).ToBeVisibleAsync();
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Long(DateOnly day) => day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    private async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(WebUrl(path));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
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
