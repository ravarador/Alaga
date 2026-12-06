using System.Globalization;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.4, task 1, in a real browser, in an organisation of its own: the director opens
/// Ava's page, which has no usual week, ticks Monday to Thursday with times, and is told about a
/// day ticked without times; once saved, the page reads the week. The Audit log names it. An
/// educator of the centre reads the week and has no form.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ChildScheduleScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheDirector_RecordsAvasUsualWeek_AndAnEducatorReadsIt()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "UsualWeek");
        var avaId = Guid.NewGuid();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var now = DateTimeOffset.UtcNow;
            var room = new Room
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees",
                AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
            };
            db.AddRange(room, new Child
            {
                Id = avaId, OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id, FirstName = "Ava", LastName = "Week",
                DateOfBirth = today.AddMonths(-20), StartDate = today.AddMonths(-2), CreatedAtUtc = now,
            });
            await db.SaveChangesAsync();
        }
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "usualweek-director", Role.Director, organisation.Id, organisation.CentreId);
        var educatorEmail = await TestAccounts.CreateAccountAsync(fixture, "usualweek-educator", Role.Educator, organisation.Id, organisation.CentreId);

        var page = await SignedInAsync(directorEmail);
        await page.GotoAsync(WebUrl($"/app/children/{avaId}"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var section = page.GetByTestId("child-usual-week");
        await Assertions.Expect(section.GetByTestId("usual-week-current")).ToHaveTextAsync("No usual week on file, so the staff schedule can't count Ava Week.");

        var form = section.GetByTestId("usual-week-form");
        await Assertions.Expect(form.GetByLabel("Starting on")).ToHaveValueAsync(today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        foreach (var day in new[] { "Monday", "Tuesday", "Wednesday", "Thursday" })
        {
            await form.GetByLabel(day, new() { Exact = true }).CheckAsync();
            await form.GetByLabel($"{day}: arrives").FillAsync("08:00");
            await form.GetByLabel($"{day}: leaves").FillAsync("16:30");
        }
        await form.GetByLabel("Friday", new() { Exact = true }).CheckAsync();
        await form.GetByRole(AriaRole.Button, new() { Name = "Save the usual week" }).ClickAsync();
        await Assertions.Expect(form.GetByTestId("usual-week-problems")).ToHaveTextAsync("Enter the times for Friday.");
        await form.GetByLabel("Friday", new() { Exact = true }).UncheckAsync();
        await form.GetByRole(AriaRole.Button, new() { Name = "Save the usual week" }).ClickAsync();
        await Assertions.Expect(section.GetByTestId("usual-week-status")).ToHaveTextAsync($"Saved the usual week from {Day(today)}.");
        await Assertions.Expect(section.GetByTestId("usual-week-current")).ToHaveTextAsync("Monday to Thursday, 8:00 AM to 4:30 PM.");
        await Assertions.Expect(section.GetByTestId("usual-week-history")).ToContainTextAsync("Everything recorded (1)");
        // The form starts again from the week in force.
        await Assertions.Expect(form.GetByLabel("Tuesday: leaves")).ToHaveValueAsync("16:30");

        await page.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(page.GetByText("Usual week recorded: Ava Week").First).ToBeVisibleAsync();

        var educator = await SignedInAsync(educatorEmail);
        await educator.GotoAsync(WebUrl($"/app/children/{avaId}"));
        await Assertions.Expect(educator.GetByTestId("usual-week-current")).ToHaveTextAsync("Monday to Thursday, 8:00 AM to 4:30 PM.");
        await Assertions.Expect(educator.GetByTestId("usual-week-form")).ToHaveCountAsync(0);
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
