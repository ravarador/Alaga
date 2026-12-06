using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using SkiaSharp;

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

    [Fact]
    public async Task ACheckInOnOneTablet_ShowsOnAnotherWithinSeconds()
    {
        // 1.2 checklist: "Open the same room on two devices; a check-in on one shows on the other within seconds."
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Classroom");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "classroom-live-director", Role.Director, organisation.Id, organisation.CentreId);
        await AddRoomsChildrenAndStaffAsync(organisation);
        var first = await UnlockedTabletAsync(directorEmail, "Busy Bees tablet", setPin: true);
        var second = await UnlockedTabletAsync(directorEmail, "Front door tablet", setPin: false);
        await Assertions.Expect(second.GetByTestId("tablet-name")).ToHaveTextAsync("Unlocked on Front door tablet");
        foreach (var tablet in new[] { first, second })
        {
            await Assertions.Expect(Tab(tablet, "Busy Bees")).ToHaveAttributeAsync("aria-pressed", "true");
            await Assertions.Expect(tablet.GetByTestId("room-count")).ToHaveTextAsync(["0", "0"]);
        }

        // A check-in on the first shows on the second without anyone touching it (5 seconds at most).
        await first.GetByRole(AriaRole.Button, new() { Name = "Check in Ava Tester" }).ClickAsync();
        await Assertions.Expect(second.GetByTestId("room-count")).ToHaveTextAsync(["1", "0"], new() { Timeout = 5_000 });
        await Assertions.Expect(second.GetByTestId("child-row").Filter(new() { HasText = "Ava Tester" }).GetByTestId("child-status"))
            .ToContainTextAsync("Here since");

        // And the other way: staff signed in and a move on the second show on the first.
        await second.GetByRole(AriaRole.Button, new() { Name = "Sign in to Busy Bees" }).ClickAsync();
        await Assertions.Expect(first.GetByTestId("staff-in-room")).ToContainTextAsync("Grace Mensah", new() { Timeout = 5_000 });
        await Assertions.Expect(first.GetByTestId("ratio-summary")).ToHaveTextAsync("1 child here · 1 staff member counting · 1 needed");
        await second.GetByLabel("Select Ava Tester").CheckAsync();
        await second.GetByLabel("Move to").SelectOptionAsync(new SelectOptionValue { Label = "Tiny Steps" });
        await second.GetByRole(AriaRole.Button, new() { Name = "Move selected" }).ClickAsync();
        await Assertions.Expect(first.GetByTestId("room-count")).ToHaveTextAsync(["0", "1"], new() { Timeout = 5_000 });
    }

    [Fact]
    public async Task WhenTheConnectionDrops_TheTabletsNotice_ListsWhatWasntConfirmed()
    {
        // Phase-1 spike, section 2, rule 4. The browser can't cut Blazor's connection on cue, so the
        // test raises Blazor's own "connection lost" event on the notice, as Blazor does.
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Classroom");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "classroom-notice-director", Role.Director, organisation.Id, organisation.CentreId);
        await AddRoomsChildrenAndStaffAsync(organisation);
        var tablet = await UnlockedTabletAsync(directorEmail);
        var notice = tablet.GetByTestId("reconnect-notice");
        await Assertions.Expect(notice).Not.ToBeVisibleAsync();

        // One entry still showing "Saving…" when the connection goes.
        await tablet.EvaluateAsync("""
            () => {
                const note = document.createElement("span");
                note.setAttribute("data-waiting", "Ben Tester checked in to Busy Bees");
                document.querySelector("main").appendChild(note);
                document.getElementById("components-reconnect-modal").dispatchEvent(
                    new CustomEvent("components-reconnect-state-changed", { detail: { state: "show" } }));
            }
            """);

        await Assertions.Expect(notice).ToBeVisibleAsync();
        await Assertions.Expect(notice).ToContainTextAsync("No connection to the server.");
        await Assertions.Expect(notice.GetByTestId("reconnect-waiting").Locator("li")).ToHaveTextAsync(["Ben Tester checked in to Busy Bees"]);
        await tablet.EvaluateAsync("""
            () => document.getElementById("components-reconnect-modal").dispatchEvent(
                new CustomEvent("components-reconnect-state-changed", { detail: { state: "hide" } }))
            """);
        await Assertions.Expect(notice).Not.ToBeVisibleAsync();

        // The office keeps Blazor's own notice.
        var office = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await office.NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await Assertions.Expect(page.Locator("#tablet-waiting")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task CheckingOut_ShowsThePickupListWithPhotos_BlocksTheRestrictedParent_AndReleasesToTheMother()
    {
        // 1.2 checklist: "Check a child out; the pickup list with photos appears, and the restricted guardian is blocked with an alert."
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Classroom");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "classroom-pickup-director", Role.Director, organisation.Id, organisation.CentreId);
        await AddRoomsChildrenAndStaffAsync(organisation);
        var avaId = await AddAvasFamilyAsync(organisation);

        // The director adds Ana's photo on Ava's page.
        var office = await SignedInPageAsync(directorEmail);
        await office.GotoAsync(WebUrl($"/app/children/{avaId}"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await office.GetByTestId("contact").Filter(new() { HasText = "Ana Tester" }).GetByTestId("photo-input").SetInputFilesAsync(new FilePayload
        {
            Name = "ana.png", MimeType = "image/png", Buffer = Png(300, 300, SKColors.Teal),
        });
        await Assertions.Expect(office.GetByTestId("child-status")).ToHaveTextAsync("Saved the photo of Ana Tester.");

        var tablet = await UnlockedTabletAsync(directorEmail);
        var ava = tablet.GetByTestId("child-row").Filter(new() { HasText = "Ava Tester" });
        await Assertions.Expect(ava.GetByTestId("pickup-flag")).ToHaveTextAsync("⛔ May not pick up: Daniel Tester");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Ava Tester" }).ClickAsync();
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Check out Ava Tester" }).ClickAsync();

        var panel = tablet.GetByTestId("check-out");
        await Assertions.Expect(panel.GetByTestId("pickup-restricted")).ToContainTextAsync("Never release Ava Tester to Daniel Tester (Father). Court order of March 3, 2026.");
        await Assertions.Expect(panel.GetByTestId("pickup-name")).ToHaveTextAsync(["Ana Tester", "Daniel Tester"]);
        var photo = panel.GetByTestId("pickup-person").Filter(new() { HasText = "Ana Tester" }).GetByTestId("avatar-photo");
        await Assertions.Expect(photo).ToHaveAttributeAsync("alt", "Photo of Ana Tester");
        // The panel can render again while the photo loads (its link is made afresh), so wait for the
        // photo in the page to load rather than read it once. If it never does, say what its address answered.
        try
        {
            await tablet.WaitForFunctionAsync("img => img.complete && img.naturalWidth > 0", await photo.ElementHandleAsync());
        }
        catch (TimeoutException)
        {
            var source = await photo.GetAttributeAsync("src");
            var answer = await tablet.APIRequest.GetAsync(new Uri(new Uri(tablet.Url), source).ToString());
            Assert.Fail($"Ana's photo didn't load on the tablet: {source} answered {answer.Status}.");
        }

        // Daniel has come: blocked, with an alert, and Ava stays checked in.
        await panel.GetByRole(AriaRole.Button, new() { Name = "Daniel Tester is here" }).ClickAsync();
        await Assertions.Expect(panel.GetByTestId("pickup-alert")).ToHaveTextAsync(
            "Do not release Ava Tester to Daniel Tester. Daniel Tester may not pick up Ava Tester: Court order of March 3, 2026. Keep Ava Tester with you and tell the director now.");
        await Assertions.Expect(ava.GetByTestId("child-status")).ToContainTextAsync("Here since");

        // Ana has come: Ava goes home with her.
        await panel.GetByRole(AriaRole.Button, new() { Name = "Release Ava Tester to Ana Tester" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Ava Tester released to Ana Tester.");
        await Assertions.Expect(ava.GetByTestId("child-status")).ToContainTextAsync("Gone home at");
        await Assertions.Expect(tablet.GetByTestId("check-out")).ToHaveCountAsync(0);
        await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);

        // The office's audit log says who Ava went home with.
        await office.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var log = office.GetByTestId("audit-log");
        await Assertions.Expect(log).ToContainTextAsync("Attendance: Ava Tester checked out");
        await Assertions.Expect(log).ToContainTextAsync("Released to: Ana Tester");
    }

    /// <summary>Ava's mother may pick her up; her father may not, by court order. Returns Ava's id.</summary>
    private async Task<Guid> AddAvasFamilyAsync(TestOrganisation organisation)
    {
        var now = DateTimeOffset.UtcNow;
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var ava = await db.Children.SingleAsync(c => c.OrganisationId == organisation.Id && c.FirstName == "Ava");
        foreach (var (name, relationship, pickup, note) in new[]
        {
            ("Ana Tester", "Mother", PickupPermission.MayPickUp, (string?)null),
            ("Daniel Tester", "Father", PickupPermission.MayNotPickUp, "Court order of March 3, 2026."),
        })
        {
            var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = name, CreatedAtUtc = now };
            db.AddRange(contact, new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = ava.Id, ContactId = contact.Id,
                Relationship = relationship, IsGuardian = true, Pickup = pickup, PickupNote = note, CreatedAtUtc = now,
            });
        }
        await db.SaveChangesAsync();
        return ava.Id;
    }

    private async Task<IPage> SignedInPageAsync(string email)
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

    private static byte[] Png(int width, int height, SKColor colour)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(colour);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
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

    /// <summary>The director sets Grace's PIN (the first time) and registers a new browser as a tablet; Grace unlocks it.</summary>
    private async Task<IPage> UnlockedTabletAsync(string directorEmail, string tabletName = "Busy Bees tablet", bool setPin = true)
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(directorEmail);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));

        await page.GotoAsync(WebUrl("/app/tablets"));
        if (setPin)
        {
            await page.GetByLabel("Staff member").SelectOptionAsync(new SelectOptionValue { Label = "Grace Mensah (Classroom Main)" });
            await page.GetByLabel("New PIN").FillAsync("2468");
            await page.GetByLabel("The same PIN again").FillAsync("2468");
            await page.GetByRole(AriaRole.Button, new() { Name = "Set PIN" }).ClickAsync();
            await Assertions.Expect(page.GetByTestId("tablets-status")).ToHaveTextAsync("PIN set.");
        }
        await page.GetByLabel("Tablet name").FillAsync(tabletName);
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
