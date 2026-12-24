using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// The buttons for the children selected, on a screen the size of a classroom tablet. They stay on top while the list
/// moves, so what they open and what they say has to come into sight too, wherever in the list the educator is. And
/// nothing moves the list while a finger is on its way to the next child.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class GroupActionsScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    // A full preschool room, so that from the end of the list its start is far out of sight.
    private static readonly string[] Children =
    [
        "Ava", "Ben", "Cleo", "Dev", "Ella", "Finn", "Gia", "Hugo", "Ines", "Jude", "Kai", "Lena",
        "Milo", "Nora", "Omar", "Pia", "Quin", "Rosa", "Sam", "Tess", "Uma", "Vera", "Wes", "Zoe",
    ];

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

    [Theory]
    [InlineData(1180, 820, false)]
    [InlineData(820, 1180, false)]
    [InlineData(1180, 820, true)]
    public async Task FromFarDownTheList_WhatTheButtonsOpenAndSay_ComesIntoSight(int width, int height, bool olderBrowser)
    {
        var tablet = await UnlockedTabletAsync(await AddCentreAsync("Grouptop"), width, height, olderBrowser);
        var bar = tablet.GetByTestId("group-actions");
        var message = tablet.GetByTestId("room-message");
        await SelectAsync(tablet, "Ava", "Ben");

        foreach (var (button, form) in new[]
        {
            ("Add to the report of selected", "report-form"), ("Add a photo of selected", "photo-form"), ("Log an observation of selected", "tablet-observation-form"),
        })
        {
            await GoToTheEndAsync(tablet);
            await Assertions.Expect(bar).ToBeInViewportAsync(new() { Ratio = 1 });
            await Button(tablet, button).ClickAsync();

            // The whole form, under buttons that are still where the finger was.
            await Assertions.Expect(tablet.GetByTestId(form)).ToBeInViewportAsync(new() { Ratio = 1 });
            var (above, below) = (await BoxAsync(bar), await BoxAsync(tablet.GetByTestId(form)));
            Assert.InRange(above.Y, 0, olderBrowser ? 48 : 12);
            Assert.InRange(below.Y, above.Y + above.Height, height);
            await Button(tablet, "Cancel").ClickAsync();
            await Assertions.Expect(tablet.GetByTestId(form)).ToHaveCountAsync(0);
        }

        // An answer, with the children still selected and then without.
        await GoToTheEndAsync(tablet);
        await Button(tablet, "Move selected").ClickAsync();
        await Assertions.Expect(message).ToHaveTextAsync("Choose the room to move them to.");
        await Assertions.Expect(message).ToBeInViewportAsync(new() { Ratio = 1 });
        await Assertions.Expect(bar).ToBeInViewportAsync(new() { Ratio = 1 });
        await Button(tablet, "Mark selected absent").ClickAsync();
        await Assertions.Expect(message).ToHaveTextAsync("Marked absent: 2 children.");
        await Assertions.Expect(message).ToBeInViewportAsync(new() { Ratio = 1 });
        await Assertions.Expect(tablet.GetByTestId("child-row").Last).ToBeInViewportAsync();
    }

    [Theory]
    [InlineData(1180, 820)]
    [InlineData(820, 1180)]
    [InlineData(600, 960)] // An 8-inch tablet.
    public async Task SelectingChildren_AndWhatTheTabletSaysOfIt_MovesNothingInTheList(int width, int height)
    {
        var tablet = await UnlockedTabletAsync(await AddCentreAsync("Groupstill"), width, height);
        var ben = tablet.GetByLabel("Select Ben Tester");
        await ben.EvaluateAsync("box => box.scrollIntoView({ block: 'center' })");
        var before = await BoxAsync(ben);

        await SelectAsync(tablet, "Ava");
        Assert.Equal(before.Y, (await BoxAsync(ben)).Y, tolerance: 1.0);
        await SelectAsync(tablet, "Ava", "Ben");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Move selected" }).EvaluateAsync("button => button.click()");
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Choose the room to move them to.");
        Assert.Equal(before.Y, (await BoxAsync(ben)).Y, tolerance: 1.0);
        await Button(tablet, "OK").ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveCountAsync(0);
        await tablet.GetByLabel("Select Ava Tester").UncheckAsync();
        await ben.UncheckAsync();
        await Assertions.Expect(tablet.GetByTestId("selected-count")).ToHaveTextAsync("0 selected");
        Assert.Equal(before.Y, (await BoxAsync(ben)).Y, tolerance: 1.0);
    }

    [Fact]
    public async Task WhatTheKeyboardGoesTo_IsNeverUnderTheButtons()
    {
        var tablet = await UnlockedTabletAsync(await AddCentreAsync("Groupkeys"), 1180, 820);
        await SelectAsync(tablet, "Ava", "Ben");
        await GoToTheEndAsync(tablet);
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Messages for Zoe Tester" }).FocusAsync();

        // Back through the list, one control at a time.
        var controls = 0;
        while (await tablet.EvaluateAsync<string>(FocusInTheList) is { Length: > 0 } where)
        {
            Assert.True(where == "in sight", $"Control {controls}, counted from the end of the list: {where}");
            controls++;
            await tablet.Keyboard.PressAsync("Shift+Tab");
        }
        // Each child has a box to select them, a button to check them in or out, and one for their messages.
        Assert.InRange(controls, 3 * Children.Length, 10 * Children.Length);
    }

    [Fact]
    public async Task OnASmallTablet_WhatCameOfAChildsButton_IsInSight()
    {
        // An 8-inch tablet, held upright. It has no room to keep the buttons on top, but the message needs only a line.
        var tablet = await UnlockedTabletAsync(await AddCentreAsync("Groupsmall"), 600, 960);
        await GoToTheEndAsync(tablet);

        await tablet.GetByRole(AriaRole.Button, new() { Name = "Sleep check for Zoe Tester" }).ClickAsync();

        await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Sleep check saved for Zoe Tester.");
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToBeInViewportAsync(new() { Ratio = 1 });
        await Assertions.Expect(tablet.GetByTestId("child-row").Last).ToBeInViewportAsync();
    }

    /// <summary>Where the control with the focus is; nothing once the focus has left the list.</summary>
    private const string FocusInTheList =
        """
        () => {
            const control = document.activeElement;
            if (!control.closest(".child-list")) {
                return "";
            }
            const [box, bar] = [control, document.querySelector("[data-testid=group-actions]")].map(e => e.getBoundingClientRect());
            return box.top >= bar.bottom && box.bottom <= innerHeight ? "in sight" : `at ${box.top} to ${box.bottom}, with the buttons down to ${bar.bottom}`;
        }
        """;

    private static ILocator Button(IPage tablet, string name) => tablet.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });

    private static async Task SelectAsync(IPage tablet, params string[] children)
    {
        foreach (var child in children)
        {
            await tablet.GetByLabel($"Select {child} Tester").CheckAsync();
        }
        await Assertions.Expect(tablet.GetByTestId("selected-count")).ToHaveTextAsync($"{children.Length} selected");
    }

    private static async Task GoToTheEndAsync(IPage tablet) =>
        await tablet.GetByTestId("child-row").Last.EvaluateAsync("child => child.scrollIntoView({ block: 'end' })");

    private static async Task<LocatorBoundingBoxResult> BoxAsync(ILocator locator)
    {
        var box = await locator.BoundingBoxAsync();
        Assert.NotNull(box);
        return box;
    }

    /// <summary>A centre with two rooms and an educator. The children are in the first room, and Zoe, the last, has been asleep for a while.</summary>
    private async Task<TestOrganisation> AddCentreAsync(string name)
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, name);
        var now = DateTimeOffset.UtcNow;
        var rooms = new[] { "Busy Bees", "Honey Bears" }.Select(room => new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = room,
            AgeGroup = AgeGroup.Preschool, LicensedCapacity = 24, SleepCheckMinutes = 15, CreatedAtUtc = now,
        }).ToList();
        var children = Children.Select(first => new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = rooms[0].Id, FirstName = first,
            LastName = "Tester", DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-40)), CreatedAtUtc = now,
        }).ToList();
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(rooms);
        db.AddRange(children);
        db.AddRange(
            new StaffMember
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = "Grace Mensah",
                Kind = StaffKind.Employee, CreatedAtUtc = now,
            },
            new AttendanceEvent
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Kind = AttendanceKind.ChildCheckedIn,
                ChildId = children[^1].Id, RoomId = rooms[0].Id, OccurredAtUtc = RecentTimes.MinutesAgo(60), ReceivedAtUtc = now,
            },
            new ReportEntry
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, ChildId = children[^1].Id, Kind = ReportEntryKind.Nap,
                StartedAtUtc = RecentTimes.MinutesAgo(30), OccurredAtUtc = RecentTimes.MinutesAgo(30), ReceivedAtUtc = now,
            });
        await db.SaveChangesAsync();
        return organisation;
    }

    /// <summary>The room of a tablet this size, unlocked.</summary>
    private async Task<IPage> UnlockedTabletAsync(TestOrganisation organisation, int width, int height, bool olderBrowser = false)
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = width, Height = height } });
        if (olderBrowser)
        {
            await OlderTabletScreenTests.PassOverNewerStylesAsync(context);
        }
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(organisation.OwnerEmail);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));

        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Staff member").SelectOptionAsync(new SelectOptionValue { Label = $"Grace Mensah ({organisation.CentreName})" });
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
        await Assertions.Expect(page.GetByTestId("child-row")).ToHaveCountAsync(Children.Length);
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
