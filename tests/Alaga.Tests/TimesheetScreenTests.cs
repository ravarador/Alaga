using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Web.Planner;
using Alaga.Web.Schedule;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.4, task 6, in a real browser, in an organisation of its own: Grace worked the
/// Monday and Tuesday of the last pay period but missed Monday's clock out. The director opens
/// Timesheets from Schedule, sees her hours against her shifts and the problem, adds the missed
/// clock out with a reason, and downloads the CSV for payroll. An educator gets no timesheets.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class TimesheetScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheDirector_SeesThePeriod_AddsAMissedClockOut_AndDownloadsTheCsv()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Timesheets");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var (from, to) = TimesheetRules.DefaultPeriod(today);
        var monday = from;
        var tuesday = from.AddDays(1);
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var now = DateTimeOffset.UtcNow;
            var grace = new StaffMember
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = "Grace Mensah", Kind = StaffKind.Employee,
                StartDate = new DateOnly(2024, 1, 8), CreatedAtUtc = now,
            };
            db.Staff.Add(grace);
            TimePunch Punch(TimePunchKind kind, DateOnly day, int hour) => new()
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, StaffMemberId = grace.Id, Kind = kind,
                AtUtc = TimesheetRules.UtcOf(day, new TimeOnly(hour, 0), Ontario), RecordedByName = grace.FullName,
            };
            db.TimePunches.AddRange(
                Punch(TimePunchKind.ClockIn, monday, 7),
                Punch(TimePunchKind.ClockIn, tuesday, 7),
                Punch(TimePunchKind.ClockOut, tuesday, 15));
            foreach (var day in new[] { monday, tuesday })
            {
                db.StaffShifts.Add(new StaffShift
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, StaffMemberId = grace.Id, Day = day,
                    StartsAt = new TimeOnly(7, 0), EndsAt = new TimeOnly(15, 0), BreakMinutes = 30, PlannedAtUtc = now, PlannedByName = "Test",
                });
            }
            await db.SaveChangesAsync();
        }
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "timesheet-director", Role.Director, organisation.Id, organisation.CentreId);
        var educatorEmail = await TestAccounts.CreateAccountAsync(fixture, "timesheet-educator", Role.Educator, organisation.Id, organisation.CentreId);

        var page = await SignedInAsync(directorEmail);
        await page.GotoAsync(WebUrl("/app/schedule"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await page.GetByTestId("schedule-timesheets-link").ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/app/schedule/timesheets"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("timesheets-heading"))
            .ToHaveTextAsync($"{organisation.CentreName}: {PlannerRules.Day(from)} to {PlannerRules.Day(to)}");
        var row = page.GetByTestId("timesheets-row").Filter(new() { HasText = "Grace Mensah" });
        await Assertions.Expect(row.GetByTestId("timesheets-worked")).ToHaveTextAsync("8 h");
        await Assertions.Expect(row.GetByTestId("timesheets-scheduled")).ToHaveTextAsync("15 h");
        await Assertions.Expect(row.GetByTestId("timesheets-difference")).ToHaveTextAsync("7 h under");
        await Assertions.Expect(row.GetByTestId("timesheets-problems")).ToHaveTextAsync("1 problem");

        await page.GetByRole(AriaRole.Button, new() { Name = "Punches for Grace Mensah" }).ClickAsync();
        var person = page.GetByTestId("timesheets-person");
        await Assertions.Expect(person.GetByTestId("timesheets-day-notes").First).ToHaveTextAsync("Clocked in at 7:00 AM with no clock out: not counted.");
        await Assertions.Expect(person.GetByTestId("timesheets-punch-text")).ToHaveTextAsync(
        [
            $"{PlannerRules.Day(monday)}, 7:00 AM: Clocked in",
            $"{PlannerRules.Day(tuesday)}, 7:00 AM: Clocked in",
            $"{PlannerRules.Day(tuesday)}, 3:00 PM: Clocked out",
        ]);

        // Without a reason, nothing is added.
        var correct = person.GetByTestId("timesheets-correct");
        await correct.Locator("#timesheets-kind").SelectOptionAsync(new SelectOptionValue { Label = "Clocked out" });
        await correct.GetByLabel("Day").FillAsync(monday.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        await correct.GetByLabel("Time").FillAsync("15:00");
        await correct.GetByRole(AriaRole.Button, new() { Name = "Add the punch" }).ClickAsync();
        await Assertions.Expect(correct.GetByTestId("timesheets-correct-problems")).ToHaveTextAsync("Say why.");
        await correct.GetByLabel("Reason for a correction").FillAsync("Forgot to clock out");
        await correct.GetByRole(AriaRole.Button, new() { Name = "Add the punch" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("timesheets-status")).ToHaveTextAsync($"Added a punch: Clocked out, {PlannerRules.Day(monday)} at 3:00 PM.");
        await Assertions.Expect(row.GetByTestId("timesheets-worked")).ToHaveTextAsync("16 h");
        await Assertions.Expect(row.GetByTestId("timesheets-difference")).ToHaveTextAsync("1 h over");
        await Assertions.Expect(row.GetByTestId("timesheets-problems")).ToHaveTextAsync("");
        await Assertions.Expect(person.GetByTestId("timesheets-day-notes").First).ToHaveTextAsync("Corrected.");
        await Assertions.Expect(person.GetByTestId("timesheets-punch").Filter(new() { HasText = "3:00 PM: Clocked out" }).First)
            .ToContainTextAsync("(added) “Forgot to clock out”");

        var download = await page.RunAndWaitForDownloadAsync(() => page.GetByTestId("timesheets-download").ClickAsync());
        Assert.EndsWith($"-{from:yyyy-MM-dd}-to-{to:yyyy-MM-dd}.csv", download.SuggestedFilename, StringComparison.Ordinal);
        var lines = (await File.ReadAllTextAsync(await download.PathAsync())).TrimStart('﻿').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(
            [
                "Staff member,Day,Scheduled hours,Hours worked,First clock in,Last clock out,Unpaid break (minutes),Corrected,Notes",
                $"Grace Mensah,{monday:yyyy-MM-dd},7.50,8.00,7:00 AM,3:00 PM,0,Yes,",
                $"Grace Mensah,{tuesday:yyyy-MM-dd},7.50,8.00,7:00 AM,3:00 PM,0,No,",
            ],
            lines);

        await page.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(page.GetByText("Punch added: Grace Mensah").First).ToBeVisibleAsync();

        // An educator can't open timesheets or download them.
        var educator = await SignedInAsync(educatorEmail);
        await educator.GotoAsync(WebUrl("/app/schedule/timesheets"));
        await Assertions.Expect(educator.GetByTestId("timesheets")).ToHaveCountAsync(0);
        var csv = await educator.APIRequest.GetAsync(
            WebUrl($"/app/schedule/timesheets.csv?centre={organisation.CentreId}&from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}"),
            new() { MaxRedirects = 0 });
        Assert.DoesNotContain("text/csv", csv.Headers.GetValueOrDefault("content-type") ?? "", StringComparison.Ordinal);
        Assert.DoesNotContain("Grace Mensah", await csv.TextAsync(), StringComparison.Ordinal);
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
