using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.5, task 3, in a real browser, in an organisation of its own: Maya and Aria are
/// checked in to Busy Bees and Liam is signed in there; Rosa is on the clock in no room. The
/// director starts a roll call from Safety: Busy Bees lists Maya, Aria and Liam, and Rosa is under
/// staff in no room. Marking each accounted for ends it with everyone accounted for, and it is
/// listed with the earlier roll calls.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class RollCallScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheDirector_StartsARollCall_AndMarksEveryRoomAccountedFor()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "RollCall");
        await AddWhoIsHereAsync(organisation);
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "rollcall-director", Role.Director, organisation.Id, organisation.CentreId);

        var page = await SignedInAsync(directorEmail);
        await page.GotoAsync(WebUrl("/app/safety"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var form = page.GetByTestId("safety-roll-call-form");
        await form.GetByRole(AriaRole.Button, new() { Name = "Start a roll call" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("safety-roll-call-problems")).ToHaveTextAsync("Say why: for example \"Fire alarm\" or \"Fire drill\".");
        await form.GetByLabel("Why").FillAsync("Fire alarm");
        await form.GetByRole(AriaRole.Button, new() { Name = "Start a roll call" }).ClickAsync();

        await page.WaitForURLAsync(url => url.Contains("/app/safety/roll-calls/", StringComparison.Ordinal));
        await Assertions.Expect(page.GetByTestId("roll-call-heading")).ToHaveTextAsync("Emergency roll call: Fire alarm");
        await Assertions.Expect(page.GetByTestId("roll-call-progress")).ToHaveTextAsync("0 of 4 accounted for.");
        await Assertions.Expect(page.GetByTestId("roll-call-room-name")).ToHaveTextAsync(["Busy Bees", "Staff not in a room"]);
        var busyBees = page.GetByTestId("roll-call-room").Filter(new() { HasText = "Busy Bees" });
        await Assertions.Expect(busyBees.GetByTestId("roll-call-person-name")).ToHaveTextAsync(["Aria Chen", "Maya Santos", "Liam Fraser (staff)"]);
        await Assertions.Expect(page.GetByTestId("roll-call-room").Filter(new() { HasText = "Staff not in a room" }).GetByTestId("roll-call-person-name"))
            .ToHaveTextAsync(["Rosa Bianchi (staff)"]);

        await page.GetByRole(AriaRole.Button, new() { Name = "Accounted for: Maya Santos" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("roll-call-progress")).ToHaveTextAsync("1 of 4 accounted for.");
        await Assertions.Expect(busyBees.GetByTestId("roll-call-room-count")).ToHaveTextAsync("1 of 3");
        foreach (var name in new[] { "Aria Chen", "Liam Fraser", "Rosa Bianchi" })
        {
            await page.GetByRole(AriaRole.Button, new() { Name = $"Accounted for: {name}" }).ClickAsync();
        }
        await Assertions.Expect(page.GetByTestId("roll-call-progress")).ToHaveTextAsync("Everyone is accounted for: 4 of 4.");
        await Assertions.Expect(page.GetByTestId("roll-call-ended")).ToContainTextAsync("Ended by Test rollcall-director");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "End the roll call" })).ToHaveCountAsync(0);

        await page.GetByRole(AriaRole.Link, new() { Name = "← Safety" }).ClickAsync();
        await page.GetByTestId("safety-past-roll-calls").Locator("summary").ClickAsync();
        await Assertions.Expect(page.GetByTestId("safety-past-roll-call")).ToContainTextAsync("Fire alarm");
        await Assertions.Expect(page.GetByTestId("safety-past-roll-call")).ToContainTextAsync("Everyone is accounted for: 4 of 4.");
        await Assertions.Expect(page.GetByTestId("safety-roll-call-open")).ToHaveCountAsync(0);

        await page.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(page.GetByText("Emergency roll call started: Fire alarm").First).ToBeVisibleAsync();
    }

    [Fact]
    public async Task QuickTaps_OnDifferentPeople_AllCount()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "QuickRollCall");
        await AddWhoIsHereAsync(organisation);
        var page = await SignedInAsync(organisation.OwnerEmail);
        await page.GotoAsync(WebUrl("/app/safety"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var form = page.GetByTestId("safety-roll-call-form");
        await form.GetByLabel("Why").FillAsync("Fire alarm");
        await form.GetByRole(AriaRole.Button, new() { Name = "Start a roll call" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("roll-call-progress")).ToHaveTextAsync("0 of 4 accounted for.");

        // One person after the other, each tapped twice, while the taps before are still being saved. Every
        // button used to be turned off meanwhile, so a tap on the next person did nothing.
        await page.EvaluateAsync(
            """
            () => document.querySelectorAll('[data-testid=roll-call-person] button')
                .forEach((button, i) => setTimeout(() => { button.click(); button.click(); }, i * 12))
            """);

        await Assertions.Expect(page.GetByTestId("roll-call-progress")).ToHaveTextAsync("Everyone is accounted for: 4 of 4.");
        await Assertions.Expect(page.GetByTestId("roll-call-person-accounted")).ToHaveCountAsync(4);
        await Assertions.Expect(page.GetByTestId("roll-call-ended")).ToContainTextAsync("Ended by Test QuickRollCall-owner");
        await Assertions.Expect(page.GetByTestId("roll-call-problems")).ToHaveCountAsync(0);
    }

    /// <summary>Maya and Aria are checked in to Busy Bees and Liam is signed in there; Rosa is on the clock in no room.</summary>
    private async Task AddWhoIsHereAsync(TestOrganisation organisation)
    {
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
            Child Child(string first, string last) => new()
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id,
                FirstName = first, LastName = last, DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
            };
            StaffMember Member(string fullName) => new()
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = fullName, Kind = StaffKind.Employee,
                StartDate = new DateOnly(2024, 1, 8), CreatedAtUtc = now,
            };
            var maya = Child("Maya", "Santos");
            var aria = Child("Aria", "Chen");
            var liam = Member("Liam Fraser");
            var rosa = Member("Rosa Bianchi");
            db.AddRange(room, maya, aria, liam, rosa);
            // A minute ago, so it is today at the centre unless the test runs in the first minute after midnight.
            var at = now.AddMinutes(-1);
            AttendanceEvent Event(AttendanceKind kind, Child? child = null, StaffMember? member = null) => new()
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Kind = kind, OccurredAtUtc = at, ReceivedAtUtc = at,
                ChildId = child?.Id, StaffMemberId = member?.Id, RoomId = room.Id,
            };
            db.AttendanceEvents.AddRange(
                Event(AttendanceKind.ChildCheckedIn, child: maya),
                Event(AttendanceKind.ChildCheckedIn, child: aria),
                Event(AttendanceKind.StaffSignedIn, member: liam));
            db.TimePunches.Add(new TimePunch
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, StaffMemberId = rosa.Id,
                Kind = TimePunchKind.ClockIn, AtUtc = at, RecordedByName = rosa.FullName,
            });
            await db.SaveChangesAsync();
        }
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
