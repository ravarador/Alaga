using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Planner;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.4, task 3, in a real browser, in an organisation of its own: six toddlers usually
/// come every weekday from 10:00 to 2:00. With only Grace on Monday, the schedule highlights the
/// hours Busy Bees needs two staff, and lists them; once Liam is scheduled from 9:00, Monday is
/// clear, and Tuesday, with nobody, still breaks.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ScheduleCheckScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task HoursThatBreakARatio_AreHighlighted_UntilEnoughStaffAreScheduled()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "RatioCheck");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var monday = PlannerRules.MondayOf(today).AddDays(7);
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var now = DateTimeOffset.UtcNow;
            var centre = await db.Centres.FindAsync(organisation.CentreId);
            centre!.OpensAt = new TimeOnly(7, 0);
            centre.ClosesAt = new TimeOnly(18, 0);
            var room = new Room
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees",
                AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
            };
            db.Rooms.Add(room);
            foreach (var i in Enumerable.Range(1, 6))
            {
                var child = new Child
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id,
                    FirstName = $"Toddler{i}", LastName = "Check", DateOfBirth = today.AddMonths(-24), StartDate = today.AddMonths(-1), CreatedAtUtc = now,
                };
                db.Children.Add(child);
                var week = new ChildSchedule
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, StartsOn = today.AddMonths(-1), RecordedAtUtc = now, RecordedByName = "Test",
                };
                foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
                {
                    week.Set(day, (new TimeOnly(10, 0), new TimeOnly(14, 0)));
                }
                db.ChildSchedules.Add(week);
            }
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
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "ratiocheck-director", Role.Director, organisation.Id, organisation.CentreId);

        var page = await SignedInAsync(directorEmail);
        await page.GotoAsync(WebUrl("/app/schedule"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var check = page.GetByTestId("schedule-check");
        await Assertions.Expect(check.GetByTestId("schedule-check-summary")).ToHaveTextAsync("40 hours this week break a ratio with the shifts planned:");

        await AddAsync(page, "Grace Mensah", monday, "07:00", "15:00");
        await Assertions.Expect(check.GetByTestId("schedule-check-summary")).ToHaveTextAsync("40 hours this week break a ratio with the shifts planned:");
        var ten = check.GetByRole(AriaRole.Cell, new() { Name = "Busy Bees, 10 AM:", Exact = false });
        await Assertions.Expect(ten).ToHaveClassAsync("breach");
        await Assertions.Expect(ten).ToHaveTextAsync("6 / 1 of 2");
        await Assertions.Expect(ten).ToHaveAttributeAsync("aria-label",
            "Busy Bees, 10 AM: 6 children, 1 staff scheduled, 2 needed. At 10:00 AM: Busy Bees needs 2 staff for 6 children; 1 scheduled.");
        await Assertions.Expect(check.GetByTestId("schedule-check-problem").First)
            .ToHaveTextAsync($"{PlannerRules.Day(monday)}, 10 AM, in Busy Bees. At 10:00 AM: Busy Bees needs 2 staff for 6 children; 1 scheduled.");
        await Assertions.Expect(check.GetByRole(AriaRole.Cell, new() { Name = "Busy Bees, 9 AM:", Exact = false })).Not.ToHaveClassAsync("breach");

        await AddAsync(page, "Liam Fraser", monday, "09:00", "17:00");
        await Assertions.Expect(check.GetByTestId("schedule-check-summary")).ToHaveTextAsync("32 hours this week break a ratio with the shifts planned:");
        await Assertions.Expect(check.GetByRole(AriaRole.Button, new() { Name = PlannerRules.Day(monday), Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(ten).Not.ToHaveClassAsync("breach");
        await Assertions.Expect(ten).ToHaveTextAsync("6 / 2");
        await check.GetByRole(AriaRole.Button, new() { Name = $"{PlannerRules.Day(monday.AddDays(1))} ⚠" }).ClickAsync();
        await Assertions.Expect(check.GetByTestId("schedule-check-day")).ToHaveAttributeAsync("aria-label", $"Ratio check, {PlannerRules.Day(monday.AddDays(1))}");
        await Assertions.Expect(ten).ToHaveClassAsync("breach");
    }

    private static async Task AddAsync(IPage page, string name, DateOnly day, string starts, string ends)
    {
        var form = page.GetByTestId("schedule-form");
        await form.Locator("#schedule-staff").SelectOptionAsync(new SelectOptionValue { Label = name });
        await form.Locator("#schedule-day").SelectOptionAsync(new SelectOptionValue { Label = PlannerRules.Day(day) });
        await form.Locator("#schedule-room").SelectOptionAsync(new SelectOptionValue { Label = "Busy Bees" });
        await form.GetByLabel("Starts").FillAsync(starts);
        await form.GetByLabel("Ends").FillAsync(ends);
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
