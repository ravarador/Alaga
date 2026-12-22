using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Web.Planner;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.4, task 2, in a real browser, in an organisation of its own: the director opens
/// Schedule from the menu on next week, is told what a shift is missing, plans Grace's Monday and
/// Tuesday and Liam's Monday, sees their hours, removes Liam's shift, and copies the week into the
/// week after. An educator has no Schedule in the menu, and the page refuses them.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ScheduleScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheDirector_PlansNextWeek_AndCopiesIt()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Scheduling");
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var now = DateTimeOffset.UtcNow;
            db.Rooms.Add(new Room
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees",
                AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
            });
            foreach (var name in new[] { "Grace Mensah", "Liam Fraser" })
            {
                db.Staff.Add(new StaffMember
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = name, Kind = StaffKind.Employee,
                    StartDate = new DateOnly(2024, 1, 8), CreatedAtUtc = now,
                });
            }
            await db.SaveChangesAsync();
        }
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "scheduling-director", Role.Director, organisation.Id, organisation.CentreId);
        var educatorEmail = await TestAccounts.CreateAccountAsync(fixture, "scheduling-educator", Role.Educator, organisation.Id, organisation.CentreId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var monday = PlannerRules.MondayOf(today).AddDays(7);

        var page = await SignedInAsync(directorEmail);
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Schedule" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/app/schedule"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("schedule-heading")).ToHaveTextAsync($"{organisation.CentreName}: {PlannerRules.WeekOf(monday)}");
        await Assertions.Expect(page.GetByTestId("schedule-staff")).ToHaveTextAsync(["Grace Mensah", "Liam Fraser"]);

        var form = page.GetByTestId("schedule-form");
        await form.GetByRole(AriaRole.Button, new() { Name = "Add the shift" }).ClickAsync();
        await Assertions.Expect(form.GetByTestId("schedule-problems").Locator("li"))
            .ToHaveTextAsync(["Choose who works.", "Choose the day.", "Enter when the shift starts and ends."]);

        await AddAsync(page, "Grace Mensah", monday, "Busy Bees", "07:00", "15:00");
        await AddAsync(page, "Grace Mensah", monday.AddDays(1), "Busy Bees", "07:00", "15:00");
        await AddAsync(page, "Liam Fraser", monday, null, "09:00", "13:00", breakMinutes: "0");
        ILocator Cell(string name, DateOnly day) => page.GetByRole(AriaRole.Cell, new() { Name = $"{name}, {PlannerRules.Day(day)}", Exact = true });
        await Assertions.Expect(Cell("Grace Mensah", monday)).ToContainTextAsync("Busy Bees, 7:00 AM to 3:00 PM, 30 min break");
        await Assertions.Expect(Cell("Liam Fraser", monday)).ToContainTextAsync("No room, 9:00 AM to 1:00 PM");
        await Assertions.Expect(page.GetByTestId("schedule-hours")).ToHaveTextAsync(["15 h", "4 h"]);

        await page.GetByRole(AriaRole.Button, new() { Name = $"Remove Liam Fraser's shift on {PlannerRules.Day(monday)}" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("schedule-status")).ToHaveTextAsync("Removed the shift.");
        await Assertions.Expect(page.GetByTestId("schedule-hours")).ToHaveTextAsync(["15 h", "0 h"]);

        await page.GetByRole(AriaRole.Button, new() { Name = "Week after →" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("schedule-heading")).ToHaveTextAsync($"{organisation.CentreName}: {PlannerRules.WeekOf(monday.AddDays(7))}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Copy the week before's shifts" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("schedule-status")).ToHaveTextAsync("Copied 2 shifts from the week before.");
        await Assertions.Expect(Cell("Grace Mensah", monday.AddDays(8))).ToContainTextAsync("Busy Bees, 7:00 AM to 3:00 PM, 30 min break");

        await page.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(page.GetByText("Shift planned: Grace Mensah").First).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Shift removed: Liam Fraser").First).ToBeVisibleAsync();

        var educator = await SignedInAsync(educatorEmail);
        await Assertions.Expect(educator.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Schedule" })).ToHaveCountAsync(0);
        await educator.GotoAsync(WebUrl("/app/schedule"));
        await Assertions.Expect(educator.GetByTestId("schedule-week")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task AShiftAfterAStaffMembersLastDay_IsFlaggedOnTheSchedule()
    {
        // QA BUG-005 (SUS-011): Rosa's shifts stay planned after her last day, next Monday.
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "SchedulingLastDay");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var monday = PlannerRules.MondayOf(today).AddDays(7);
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var now = DateTimeOffset.UtcNow;
            var rosa = new StaffMember
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = "Rosa Bianchi", Kind = StaffKind.Employee,
                StartDate = new DateOnly(2024, 1, 8), EndDate = monday, CreatedAtUtc = now,
            };
            db.Staff.Add(rosa);
            foreach (var day in new[] { monday, monday.AddDays(1) })
            {
                db.StaffShifts.Add(new StaffShift
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, StaffMemberId = rosa.Id,
                    Day = day, StartsAt = new TimeOnly(9, 0), EndsAt = new TimeOnly(14, 0), PlannedAtUtc = now, PlannedByName = "Test",
                });
            }
            await db.SaveChangesAsync();
        }
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "scheduling-lastday", Role.Director, organisation.Id, organisation.CentreId);

        var page = await SignedInAsync(directorEmail);
        await page.GotoAsync(WebUrl("/app/schedule"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        ILocator Cell(DateOnly day) => page.GetByRole(AriaRole.Cell, new() { Name = $"Rosa Bianchi, {PlannerRules.Day(day)}", Exact = true });
        await Assertions.Expect(Cell(monday).GetByTestId("schedule-gap")).ToHaveCountAsync(0);
        await Assertions.Expect(Cell(monday.AddDays(1)).GetByTestId("schedule-gap")).ToHaveTextAsync("Gap: after their last day");
        await Assertions.Expect(page.GetByTestId("schedule-away")).ToContainTextAsync("1 shift falls on a day its staff member doesn't work here");
        await Assertions.Expect(page.GetByTestId("schedule-away")).ToContainTextAsync($"Rosa Bianchi, {PlannerRules.Day(monday.AddDays(1))}");
    }

    private static async Task AddAsync(IPage page, string name, DateOnly day, string? room, string starts, string ends, string breakMinutes = "30")
    {
        var form = page.GetByTestId("schedule-form");
        await form.Locator("#schedule-staff").SelectOptionAsync(new SelectOptionValue { Label = name });
        await form.Locator("#schedule-day").SelectOptionAsync(new SelectOptionValue { Label = PlannerRules.Day(day) });
        await form.Locator("#schedule-room").SelectOptionAsync(new SelectOptionValue { Label = room ?? "No room (doesn't count toward a room's ratio)" });
        await form.GetByLabel("Starts").FillAsync(starts);
        await form.GetByLabel("Ends").FillAsync(ends);
        await form.GetByLabel("Unpaid break, in minutes").FillAsync(breakMinutes);
        await form.GetByRole(AriaRole.Button, new() { Name = "Add the shift" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("schedule-status")).ToHaveTextAsync($"Added {name}'s shift on {PlannerRules.Day(day)}.");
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
