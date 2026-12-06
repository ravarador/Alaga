using System.Globalization;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.2, task 2, in a real browser, in an organisation of its own. With the demo clock on
/// a weekday no other test uses (19 to 21 days on), Maya and Leo are checked in to Busy Bees and
/// Aria isn't. The owner plans "Leaf rubbings" for today, presses "Mark done": Maya and Leo are
/// offered and ticked, Aria isn't. With nobody ticked they're told to choose; with Maya alone it is
/// done and in her report only, it can no longer be taken off the plan, and the audit log has it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class PlannerDoneScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task OnItsDay_TheOwnerMarksAnActivityDone_ForTheChildrenWhoTookPart()
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(19);
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            day = day.AddDays(1);
        }
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "PlannerDone");
        var roomId = Guid.NewGuid();
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var now = DateTimeOffset.UtcNow;
            db.Rooms.Add(new Room
            {
                Id = roomId, OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees", AgeGroup = AgeGroup.Toddler,
                LicensedCapacity = 15, CreatedAtUtc = now,
            });
            Child Child(string first, string last) => new()
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = roomId,
                FirstName = first, LastName = last, DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
            };
            var maya = Child("Maya", "Santos");
            var leo = Child("Leo", "Okafor");
            db.Children.AddRange(maya, leo, Child("Aria", "Chen"));
            // Maya and Leo are checked in at 8:00 that day; Aria isn't.
            var eight = new DateTimeOffset(day.ToDateTime(new TimeOnly(8, 0)), Ontario.GetUtcOffset(day.ToDateTime(new TimeOnly(8, 0))));
            foreach (var child in new[] { maya, leo })
            {
                db.AttendanceEvents.Add(new AttendanceEvent
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Kind = AttendanceKind.ChildCheckedIn,
                    ChildId = child.Id, RoomId = roomId, OccurredAtUtc = eight.ToUniversalTime(), ReceivedAtUtc = eight.ToUniversalTime(),
                });
            }
            await db.SaveChangesAsync();
        }

        var office = await SignedInAsync(organisation.OwnerEmail);
        try
        {
            office = await MoveClockAsync(office, organisation.OwnerEmail, day, "10:00");
            await office.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await office.GetByRole(AriaRole.Navigation, new() { Name = "Main menu" }).GetByRole(AriaRole.Link, new() { Name = "Planner" }).ClickAsync();
            await Assertions.Expect(office.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Planner");
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();

            var week = office.GetByTestId("planner-week");
            await week.GetByRole(AriaRole.Button, new() { Name = "This week" }).ClickAsync();
            await Assertions.Expect(week.GetByTestId("planner-heading")).ToHaveTextAsync($"Busy Bees: Week of {Day(MondayOf(day))}");
            var form = week.GetByTestId("planner-form");
            await form.Locator("#planner-day").SelectOptionAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await form.Locator("#planner-title").FillAsync("Leaf rubbings");
            await form.GetByLabel("Expression").CheckAsync();
            await form.GetByRole(AriaRole.Button, new() { Name = "Add to the plan" }).ClickAsync();
            await Assertions.Expect(week.GetByTestId("planner-status")).ToHaveTextAsync($"Planned Leaf rubbings for {Day(day)}.");

            var today = week.GetByRole(AriaRole.Region, new() { Name = Day(day) });
            await today.GetByRole(AriaRole.Button, new() { Name = "Mark Leaf rubbings done" }).ClickAsync();
            var done = today.GetByTestId("planner-done-form");
            await Assertions.Expect(done.GetByRole(AriaRole.Checkbox)).ToHaveCountAsync(2);
            await Assertions.Expect(done.GetByLabel("Maya Santos")).ToBeCheckedAsync();
            await Assertions.Expect(done.GetByLabel("Leo Okafor")).ToBeCheckedAsync();
            await Assertions.Expect(done.GetByLabel("Aria Chen")).ToHaveCountAsync(0);

            await done.GetByLabel("Maya Santos").UncheckAsync();
            await done.GetByLabel("Leo Okafor").UncheckAsync();
            await done.GetByRole(AriaRole.Button, new() { Name = "Put it in their reports" }).ClickAsync();
            await Assertions.Expect(done.GetByTestId("planner-done-problems")).ToHaveTextAsync("Choose the children who took part.");

            await done.GetByLabel("Maya Santos").CheckAsync();
            await done.GetByRole(AriaRole.Button, new() { Name = "Put it in their reports" }).ClickAsync();
            await Assertions.Expect(week.GetByTestId("planner-status")).ToHaveTextAsync("Leaf rubbings is done, and in the reports of Maya Santos.");
            await Assertions.Expect(today.GetByTestId("planned-activity-done")).ToHaveTextAsync("Done: in the reports of Maya Santos.");
            await Assertions.Expect(today.GetByRole(AriaRole.Button, new() { Name = "Take Leaf rubbings off the plan" })).ToHaveCountAsync(0);
            await Assertions.Expect(today.GetByRole(AriaRole.Button, new() { Name = "Mark Leaf rubbings done" })).ToHaveCountAsync(0);

            // Maya's report has the entry; Leo's has none.
            await office.GotoAsync(WebUrl("/app/reports"));
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            var rows = office.GetByTestId("report-row");
            await Assertions.Expect(rows.Filter(new() { HasText = "Maya Santos" }).Locator("td").First).ToHaveTextAsync("1");
            await Assertions.Expect(rows.Filter(new() { HasText = "Leo Okafor" }).Locator("td").First).ToHaveTextAsync("0");

            await office.GotoAsync(WebUrl("/app/audit"));
            await Assertions.Expect(office.GetByText("Activity marked done: Leaf rubbings")).ToBeVisibleAsync();
        }
        finally
        {
            await office.GotoAsync(WebUrl("/app/demo-clock"));
            var reset = office.GetByRole(AriaRole.Button, new() { Name = "Back to the real time" });
            if (await reset.CountAsync() > 0)
            {
                await reset.ClickAsync();
                await Assertions.Expect(office.GetByTestId("demo-clock-status")).ToHaveTextAsync("The clock shows the real time again.");
            }
        }
    }

    private static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    private static string Day(DateOnly day) => day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture);

    /// <summary>Moves the demo clock, then signs in again: weeks on, the earlier sign-in has expired.</summary>
    private async Task<IPage> MoveClockAsync(IPage office, string email, DateOnly day, string time)
    {
        await office.GotoAsync(WebUrl("/app/demo-clock"));
        await office.GetByLabel("Date").FillAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await office.GetByLabel("Time").FillAsync(time);
        await office.GetByRole(AriaRole.Button, new() { Name = "Set the clock" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("demo-clock-status").Or(office.GetByRole(AriaRole.Heading, new() { Name = "Sign in" }))).ToBeVisibleAsync();
        var again = await SignedInAsync(email);
        await Assertions.Expect(again.GetByTestId("demo-clock-banner"))
            .ToContainTextAsync(day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture));
        return again;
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
