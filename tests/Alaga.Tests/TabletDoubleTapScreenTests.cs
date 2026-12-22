using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Double taps on a classroom tablet, in a real browser. The screen changes a moment after a tap, so the
/// second tap finds the same button, or the button that has moved under the finger. Either way each thing
/// is done once, to the child or person who was tapped.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class TabletDoubleTapScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    // Two taps of a finger, or two clicks of a mouse, 150 ms apart by the page's clock. The second comes once
    // another button is at the same place, however long the server took to change the screen. Returns that
    // button's name.
    private const string TapAgainWhenTheScreenMoves =
        """
        (button, pointer) => new Promise(done => {
            const box = button.getBoundingClientRect();
            const [x, y] = [box.x + box.width / 2, box.y + box.height / 2];
            const under = () => document.elementFromPoint(x, y)?.closest("button");
            const [first, start] = [button.getAttribute("aria-label"), performance.now()];
            const tap = (after, count) => {
                // Only a mouse's clicks are counted by the browser.
                const click = new PointerEvent("click", {
                    bubbles: true, cancelable: true, clientX: x, clientY: y, pointerType: pointer, detail: pointer === "mouse" ? count : 1,
                });
                Object.defineProperty(click, "timeStamp", { value: start + after });
                under().dispatchEvent(click);
            };
            const screen = new MutationObserver(() => {
                const now = under()?.getAttribute("aria-label");
                if (now && now !== first) {
                    screen.disconnect();
                    tap(150, 2);
                    done(now);
                }
            });
            screen.observe(document.body, { subtree: true, childList: true, attributes: true, characterData: true });
            tap(0, 1);
        })
        """;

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
    public async Task TwoTapsOnOneButton_DoItOnce()
    {
        var organisation = await AddCentreAsync("Doubletap", ["Grace Mensah", "Sam Rivera"]);
        var tablet = await UnlockedTabletAsync(organisation, "Grace Mensah");

        // Grace, who unlocked the tablet, is offered. After she signs in, nobody is: Sam used to be, and the
        // second tap signed Sam in too.
        await Assertions.Expect(tablet.Locator("#staff-sign-in option:checked")).ToHaveTextAsync("Grace Mensah");
        await TapTwiceAsync(tablet, "Sign in to Busy Bees");
        await Assertions.Expect(tablet.GetByTestId("staff-in-room")).ToContainTextAsync("Grace Mensah");
        await Assertions.Expect(tablet.Locator("#staff-sign-in option:checked")).ToHaveTextAsync("Choose a person");

        await TapTwiceAsync(tablet, "Check in Ava Tester");
        await Assertions.Expect(tablet.GetByRole(AriaRole.Button, new() { Name = "Check out Ava Tester" })).ToBeVisibleAsync();
        await SelectAsync(tablet, "Ben Tester", "Cleo Tester");
        await TapTwiceAsync(tablet, "Check in selected");
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Checked in: 2 children.");

        // Dev has been asleep for a while.
        await TapTwiceAsync(tablet, "Sleep check for Dev Tester");
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Sleep check saved for Dev Tester.");

        await tablet.GetByRole(AriaRole.Button, new() { Name = "Messages for Ava Tester" }).ClickAsync();
        await tablet.GetByLabel("Reply to Ava Tester's family").FillAsync("Ava is painting.");
        await TapTwiceAsync(tablet, "Send the reply");
        await Assertions.Expect(tablet.GetByTestId("message-text")).ToHaveTextAsync(["Ava is painting."]);
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Close the messages" }).ClickAsync();

        await SelectAsync(tablet, "Ava Tester");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Add a photo of selected" }).ClickAsync();
        await FileInputs.ChooseAsync(tablet.GetByLabel("Take or choose the photo"), Path.Combine(AppContext.BaseDirectory, "TestData", "phone-photo-turned.jpg"));
        await Assertions.Expect(tablet.GetByTestId("photo-chosen")).ToHaveTextAsync("phone-photo-turned.jpg");
        await TapTwiceAsync(tablet, "Save the photo");
        await Assertions.Expect(tablet.GetByTestId("photo-form")).ToHaveCountAsync(0);

        await SelectAsync(tablet, "Ava Tester");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Log an observation of selected" }).ClickAsync();
        await tablet.GetByLabel("What you saw").FillAsync("Painted a rainbow.");
        await tablet.GetByLabel("Belonging").CheckAsync();
        await TapTwiceAsync(tablet, "Log the observation");
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Observation logged for Ava Tester.");

        await tablet.GetByRole(AriaRole.Button, new() { Name = "Check out Ava Tester" }).ClickAsync();
        await TapTwiceAsync(tablet, "Release Ava Tester to Ana Tester");
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Ava Tester released to Ana Tester.");
        await TapTwiceAsync(tablet, "Sign out Grace Mensah");
        await Assertions.Expect(tablet.GetByTestId("no-staff-in-room")).ToBeVisibleAsync();
        await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);
        await Assertions.Expect(tablet.GetByTestId("entry-refused")).ToHaveCountAsync(0);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var staff = await db.Staff.Where(s => s.OrganisationId == organisation.Id).ToDictionaryAsync(s => s.Id, s => s.FullName);
        var children = await db.Children.Where(c => c.OrganisationId == organisation.Id).ToDictionaryAsync(c => c.Id, c => c.FirstName);
        var events = await db.AttendanceEvents.Where(e => e.OrganisationId == organisation.Id && e.TabletId != null).ToListAsync();
        Assert.Equal(
            [
                "Ava ChildCheckedIn", "Ava ChildCheckedOut", "Ben ChildCheckedIn", "Cleo ChildCheckedIn",
                "Grace Mensah StaffSignedIn", "Grace Mensah StaffSignedOut",
            ],
            events.Select(e => $"{(e.ChildId is { } child ? children[child] : staff[e.StaffMemberId!.Value])} {e.Kind}").Order(StringComparer.Ordinal));
        Assert.Single(await db.ReportEntries.Where(e => e.OrganisationId == organisation.Id && e.Kind == ReportEntryKind.SleepCheck).ToListAsync());
        Assert.Single(await db.Messages.Where(m => m.OrganisationId == organisation.Id).ToListAsync());
        Assert.Single(await db.Photos.Where(p => p.OrganisationId == organisation.Id).ToListAsync());
        Assert.Single(await db.Observations.Where(o => o.OrganisationId == organisation.Id).ToListAsync());
    }

    [Theory]
    [InlineData("touch")]
    [InlineData("mouse")]
    public async Task ASecondTap_OnAButtonThatMovedUnderTheFinger_IsIgnored(string pointer)
    {
        // Two names as wide as each other, so Ann Lea's button takes the place of Ann Lae's.
        var organisation = await AddCentreAsync("Movedbutton", ["Ann Lea", "Ann Lae", "Grace Mensah"]);
        var tablet = await UnlockedTabletAsync(organisation, "Grace Mensah");
        foreach (var name in new[] { "Ann Lea", "Ann Lae" })
        {
            await tablet.Locator("#staff-sign-in").SelectOptionAsync(new SelectOptionValue { Label = name });
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Busy Bees" }).ClickAsync();
            await Assertions.Expect(tablet.GetByRole(AriaRole.Button, new() { Name = $"Sign out {name}" })).ToBeVisibleAsync();
        }
        await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);

        var signOut = tablet.GetByRole(AriaRole.Button, new() { Name = "Sign out Ann Lae" });
        await signOut.ScrollIntoViewIfNeededAsync();
        Assert.Equal("Sign out Ann Lea", await signOut.EvaluateAsync<string>(TapAgainWhenTheScreenMoves, pointer));
        await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);
        await Assertions.Expect(tablet.GetByTestId("staff-in-room")).ToHaveCountAsync(1);
        await Assertions.Expect(tablet.GetByTestId("staff-in-room")).ToContainTextAsync("Ann Lea");

        // A click meant for Ann Lea signs her out.
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign out Ann Lea" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("no-staff-in-room")).ToBeVisibleAsync();
    }

    /// <summary>Both taps in one go reach the server together, as they do over a slow connection.</summary>
    private static async Task TapTwiceAsync(IPage tablet, string button) =>
        await tablet.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).EvaluateAsync("button => { button.click(); button.click(); }");

    private static async Task SelectAsync(IPage tablet, params string[] children)
    {
        foreach (var child in children)
        {
            await tablet.GetByLabel($"Select {child}").CheckAsync();
        }
        await Assertions.Expect(tablet.GetByTestId("selected-count")).ToHaveTextAsync($"{children.Length} selected");
    }

    /// <summary>
    /// A centre with a toddler room that checks sleeping children, its staff, and four children: Ana may pick
    /// Ava up, and Dev came in and fell asleep a while ago.
    /// </summary>
    private async Task<TestOrganisation> AddCentreAsync(string name, string[] staff)
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, name);
        var now = DateTimeOffset.UtcNow;
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, SleepCheckMinutes = 15, CreatedAtUtc = now,
        };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Add(room);
        var children = new[] { "Ava", "Ben", "Cleo", "Dev" }.Select(first => new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id, FirstName = first,
            LastName = "Tester", DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-20)), CreatedAtUtc = now,
        }).ToList();
        db.AddRange(children);
        db.AddRange(staff.Select(person => new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = person,
            Kind = StaffKind.Employee, CreatedAtUtc = now,
        }));
        var ana = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Ana Tester", CreatedAtUtc = now };
        db.AddRange(ana, new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = children[0].Id, ContactId = ana.Id,
            Relationship = "Mother", IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now,
        });
        db.AddRange(
            new AttendanceEvent
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Kind = AttendanceKind.ChildCheckedIn,
                ChildId = children[3].Id, RoomId = room.Id, OccurredAtUtc = RecentTimes.MinutesAgo(60), ReceivedAtUtc = now,
            },
            new ReportEntry
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, ChildId = children[3].Id, Kind = ReportEntryKind.Nap,
                StartedAtUtc = RecentTimes.MinutesAgo(30), OccurredAtUtc = RecentTimes.MinutesAgo(30), ReceivedAtUtc = now,
            });
        await db.SaveChangesAsync();
        return organisation;
    }

    private async Task<IPage> UnlockedTabletAsync(TestOrganisation organisation, string person)
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(organisation.OwnerEmail);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));

        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Staff member").SelectOptionAsync(new SelectOptionValue { Label = $"{person} ({organisation.CentreName})" });
        await page.GetByLabel("New PIN").FillAsync("2468");
        await page.GetByLabel("The same PIN again").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Set PIN" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("tablets-status")).ToHaveTextAsync("PIN set.");
        await page.GetByLabel("Tablet name").FillAsync("Busy Bees tablet");
        await page.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));

        await page.GetByLabel(person).CheckAsync();
        await page.GetByLabel("Your PIN").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet/home"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
