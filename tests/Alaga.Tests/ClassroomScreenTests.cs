using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.2, task 5: the room screen on an unlocked classroom tablet, in a real browser. The
/// 1.2 checklist's items for one tablet: five toddlers with one educator and no warning, the
/// sixth warns; five children marked absent at once; a child moved to another room updates both
/// rooms' counts. What was entered is still there after a reload, because it was saved.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ClassroomScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly string[] FirstNames = ["Ava", "Ben", "Cleo", "Dev", "Eli", "Fay", "Gus", "Hana", "Ivy", "Jun", "Kai"];

    private IPlaywright playwright = null!;
    private IBrowser browser = null!;

    public async Task InitializeAsync()
    {
        var exitCode = Microsoft.Playwright.Program.Main(["install", "chromium"]);
        Assert.Equal(0, exitCode);
        playwright = await Playwright.CreateAsync();
        browser = await playwright.Chromium.LaunchAsync(new() { Args = ["--no-proxy-server"] });
    }

    public async Task DisposeAsync()
    {
        await browser.DisposeAsync();
        playwright.Dispose();
    }

    [Fact]
    public async Task OnATablet_AnEducatorChecksChildrenIn_SeesTheRatio_MarksSeveralAbsent_AndMovesAChild()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Classroom");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "classroom-director", Role.Director, organisation.Id, organisation.CentreId);
        var (busyBees, _) = await AddRoomsChildrenAndStaffAsync(organisation);
        var tablet = await UnlockedTabletAsync(directorEmail);

        // Grace signs herself in to Busy Bees: she is offered first.
        await Assertions.Expect(Tab(tablet, "Busy Bees")).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(tablet.GetByTestId("no-staff-in-room")).ToBeVisibleAsync();
        await Assertions.Expect(tablet.Locator("#staff-sign-in option:checked")).ToHaveTextAsync("Grace Mensah");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Busy Bees" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("staff-in-room")).ToContainTextAsync("Grace Mensah");

        // Five toddlers with one educator: no warning.
        foreach (var name in FirstNames.Take(5))
        {
            await tablet.GetByRole(AriaRole.Button, new() { Name = $"Check in {name} Tester" }).ClickAsync();
        }
        await Assertions.Expect(tablet.GetByTestId("ratio-summary")).ToHaveTextAsync("5 children here · 1 staff member counting · 1 needed");
        await Assertions.Expect(tablet.GetByTestId("ratio-full")).ToBeVisibleAsync();
        await Assertions.Expect(tablet.GetByTestId("ratio-warning")).ToHaveCountAsync(0);
        await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);
        await Assertions.Expect(tablet.GetByTestId("child-row").Filter(new() { HasText = "Ava Tester" }).GetByTestId("health-badge")).ToHaveTextAsync("⚠ Severe: Peanuts");

        // The sixth brings the warning, with its source.
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Fay Tester" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("ratio-warning")).ToContainTextAsync(
            "Busy Bees needs 2 staff for 6 children; 1 signed in. O. Reg. 137/15, s. 8(1) and Schedule 1.");
        await Assertions.Expect(Tab(tablet, "Busy Bees")).ToContainTextAsync(", over ratio");
        await Assertions.Expect(Tab(tablet, "Busy Bees").GetByTestId("room-count")).ToHaveTextAsync("6");

        // Five children absent at once.
        foreach (var name in FirstNames.Skip(6).Take(5))
        {
            await tablet.GetByLabel($"Select {name} Tester").CheckAsync();
        }
        await Assertions.Expect(tablet.GetByTestId("selected-count")).ToHaveTextAsync("5 selected");
        await tablet.GetByLabel("Reason for absence (optional)").FillAsync("Flu going around");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Mark selected absent" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Marked absent: 5 children.");
        await Assertions.Expect(tablet.GetByTestId("child-status").GetByText("Absent today")).ToHaveCountAsync(5);

        // Fay moves to Tiny Steps: both rooms' counts update and Busy Bees is within ratio again.
        await tablet.GetByLabel("Select Fay Tester").CheckAsync();
        await tablet.GetByLabel("Move to").SelectOptionAsync(new SelectOptionValue { Label = "Tiny Steps" });
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Move selected" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Moved to Tiny Steps: 1 child.");
        await Assertions.Expect(tablet.GetByTestId("room-count")).ToHaveTextAsync(["5", "1"]);
        await Assertions.Expect(tablet.GetByTestId("ratio-warning")).ToHaveCountAsync(0);
        await Assertions.Expect(tablet.GetByTestId("child-row").Filter(new() { HasText = "Fay Tester" }).GetByTestId("child-status"))
            .ToContainTextAsync("In Tiny Steps since");

        // Tiny Steps has Fay and nobody signed in: over ratio there.
        await Assertions.Expect(Tab(tablet, "Tiny Steps")).ToContainTextAsync(", over ratio");
        await Tab(tablet, "Tiny Steps").ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("ratio-warning")).ToContainTextAsync("Tiny Steps needs 1 staff for 1 child; 0 signed in.");
        await Assertions.Expect(tablet.GetByTestId("child-row")).ToHaveCountAsync(1);

        // Everything was saved: a reload shows the same day.
        await tablet.ReloadAsync();
        await Assertions.Expect(tablet.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(tablet.GetByTestId("room-count")).ToHaveTextAsync(["5", "1"]);
        await Assertions.Expect(tablet.GetByTestId("child-status").GetByText("Absent today")).ToHaveCountAsync(5);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(organisation.Id));
        var events = await db.AttendanceEvents.Where(e => e.CentreId == organisation.CentreId).ToListAsync();
        Assert.Equal(1 + 6 + 5 + 1, events.Count);
        Assert.All(events, e => Assert.NotNull(e.TabletId));
        Assert.Equal(5, events.Count(e => e.Kind == Alaga.Ratios.AttendanceKind.ChildAbsent && e.Note == "Flu going around"));
        Assert.Contains(events, e => e.Kind == Alaga.Ratios.AttendanceKind.StaffSignedIn && e.RoomId == busyBees);
    }

    /// <summary>Busy Bees (toddlers) with eleven toddlers, Tiny Steps (infants) with none; Grace and Sam on staff.</summary>
    private async Task<(Guid BusyBees, Guid TinySteps)> AddRoomsChildrenAndStaffAsync(TestOrganisation organisation)
    {
        var now = DateTimeOffset.UtcNow;
        Room Room(string name, AgeGroup ageGroup, int capacity) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = name,
            AgeGroup = ageGroup, LicensedCapacity = capacity, CreatedAtUtc = now,
        };
        var busyBees = Room("Busy Bees", AgeGroup.Toddler, 15);
        var tinySteps = Room("Tiny Steps", AgeGroup.Infant, 10);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(busyBees, tinySteps);
        // Twenty months old today: a toddler whatever day the test runs.
        var born = DateOnly.FromDateTime(DateTime.Today.AddMonths(-20));
        foreach (var name in FirstNames)
        {
            var child = new Child
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = busyBees.Id,
                FirstName = name, LastName = "Tester", DateOfBirth = born, CreatedAtUtc = now,
            };
            if (name == "Ava")
            {
                child.HealthAlerts.Add(new HealthAlert
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, Kind = HealthAlertKind.Allergy, Name = "Peanuts",
                    IsSevere = true, CreatedAtUtc = now,
                });
            }
            db.Children.Add(child);
        }
        foreach (var (name, kind) in new[] { ("Grace Mensah", StaffKind.Employee), ("Sam Rivera", StaffKind.Supervisor) })
        {
            db.Staff.Add(new StaffMember
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = name,
                Kind = kind, CreatedAtUtc = now,
            });
        }
        await db.SaveChangesAsync();
        return (busyBees.Id, tinySteps.Id);
    }

    /// <summary>The director sets Grace's PIN and registers this browser as a tablet; Grace unlocks it.</summary>
    private async Task<IPage> UnlockedTabletAsync(string directorEmail)
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(directorEmail);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));

        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Staff member").SelectOptionAsync(new SelectOptionValue { Label = "Grace Mensah (Classroom Main)" });
        await page.GetByLabel("New PIN").FillAsync("2468");
        await page.GetByLabel("The same PIN again").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Set PIN" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("tablets-status")).ToHaveTextAsync("PIN set.");
        await page.GetByLabel("Tablet name").FillAsync("Busy Bees tablet");
        await page.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));

        await page.GetByLabel("Grace Mensah").CheckAsync();
        await page.GetByLabel("Your PIN").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet/home"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        return page;
    }

    private static ILocator Tab(IPage page, string room) => page.GetByTestId("room-tab").Filter(new() { HasText = room });

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
