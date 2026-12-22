using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// The office's view of the classrooms, in a real browser beside a classroom tablet at a Calgary
/// daycare. Each check-in, a room going over its ratio and coming back, and the day's numbers on the
/// first page show in the office by themselves. In French on a phone too; an educator has neither.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AttendancePageScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly string[] FirstNames = ["Ava", "Ben", "Cleo", "Dev", "Eli", "Fay", "Gus"];

    private const string OverRatio = "Poplar needs 2 staff for 7 children; 1 signed in. Alta. Reg. 143/2008, Schedule 1, s. 27(1).";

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
    public async Task WhatHappensOnTheTablet_ShowsInTheOfficeByItself()
    {
        var place = await CalgaryAsync();
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "attendance-director", Role.Director, place.Organisation.Id, place.Organisation.CentreId);

        // The director has the first page open, and Attendance beside it from the menu.
        var first = await SignedInAsync(directorEmail);
        await Assertions.Expect(first.GetByTestId("number-children")).ToHaveTextAsync("0 of 7 children in");
        await Assertions.Expect(first.GetByTestId("number-others")).ToHaveTextAsync("7 not here yet");
        await Assertions.Expect(first.GetByTestId("number-rooms")).ToHaveTextAsync("All 2 rooms within ratio");
        await Assertions.Expect(first.GetByTestId("number-entries")).ToHaveTextAsync("0 report entries today");
        await Assertions.Expect(first.GetByTestId("number-unread")).ToHaveTextAsync("No unread messages");
        var office = await first.Context.NewPageAsync();
        await office.GotoAsync(WebUrl("/app"));
        await office.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Attendance", Exact = true }).ClickAsync();
        await office.WaitForURLAsync(WebUrl("/app/attendance"));
        await Assertions.Expect(office.GetByTestId("children-in")).ToHaveTextAsync("0 of 7 children in");
        await Assertions.Expect(office.GetByTestId("attendance-room-name")).ToHaveTextAsync(["After school", "Poplar"]);
        await Assertions.Expect(office.GetByTestId("attendance-state")).ToHaveTextAsync(["Nobody here now", "Nobody here now"]);
        await Assertions.Expect(office.GetByTestId("attendance-nothing-yet")).ToHaveTextAsync("Nobody has checked in today.");
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        // Gone after a reload, so the end of the test can tell that nobody pressed one.
        await first.EvaluateAsync("() => { window.sameLoad = true; }");
        await office.EvaluateAsync("() => { window.sameLoad = true; }");

        // On the tablet, Grace takes in six two-year-olds: the most for one educator.
        var tablet = await UnlockedTabletAsync(directorEmail, place.Organisation.CentreName);
        await Tab(tablet, "Poplar").ClickAsync();
        await SignInToPoplarAsync(tablet, "Grace Mensah");
        foreach (var name in FirstNames.Take(6))
        {
            await tablet.GetByRole(AriaRole.Button, new() { Name = $"Check in {name} Tester" }).ClickAsync();
        }
        var poplar = office.GetByTestId("attendance-room").Filter(new() { Has = office.GetByRole(AriaRole.Heading, new() { Name = "Poplar" }) });
        await Assertions.Expect(office.GetByTestId("children-in")).ToHaveTextAsync("6 of 7 children in");
        await Assertions.Expect(office.GetByTestId("children-others")).ToHaveTextAsync("1 not here yet");
        await Assertions.Expect(poplar.GetByTestId("attendance-rule")).ToHaveTextAsync("19 months to under 3 years: ratio 1:6, groups of up to 12");
        await Assertions.Expect(poplar.GetByTestId("attendance-counts")).ToHaveTextAsync("6 children here · 1 staff member counting");
        await Assertions.Expect(poplar.GetByTestId("attendance-state")).ToHaveTextAsync("At the limit");
        await Assertions.Expect(poplar.GetByTestId("attendance-staff")).ToHaveTextAsync("Staff: Grace Mensah");
        await Assertions.Expect(office.GetByTestId("attendance-finding")).ToHaveCountAsync(0);

        // The seventh is one too many: in words on both pages, by the rule the tablet names.
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Gus Tester" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("ratio-warning")).ToContainTextAsync(OverRatio);
        await Assertions.Expect(poplar.GetByTestId("attendance-state")).ToHaveTextAsync("Over ratio");
        await Assertions.Expect(poplar.GetByTestId("attendance-finding")).ToHaveTextAsync(OverRatio);
        await Assertions.Expect(office.GetByTestId("attendance-latest").First).ToContainTextAsync("Gus Tester checked in to Poplar");
        await Assertions.Expect(first.GetByTestId("number-children")).ToHaveTextAsync("7 of 7 children in");
        await Assertions.Expect(first.GetByTestId("number-others")).ToHaveCountAsync(0);
        await Assertions.Expect(first.GetByTestId("number-rooms")).ToHaveTextAsync("1 of 2 rooms over ratio");
        await Assertions.Expect(first.GetByTestId("number-rooms-over")).ToHaveTextAsync("Poplar");

        // Tess comes in to help, and both pages are calm again.
        await SignInToPoplarAsync(tablet, "Tess Laurier");
        await Assertions.Expect(poplar.GetByTestId("attendance-state")).ToHaveTextAsync("Within ratio, room for 5 more");
        await Assertions.Expect(office.GetByTestId("attendance-finding")).ToHaveCountAsync(0);
        await Assertions.Expect(first.GetByTestId("number-rooms")).ToHaveTextAsync("All 2 rooms within ratio");

        // A note for a family counts among the day's report entries.
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Ava Tester" }).ClickAsync();
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Add an entry" }).ClickAsync();
        await tablet.GetByLabel("What", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Note" });
        await tablet.GetByLabel("Note", new() { Exact = true }).FillAsync("Built a tall tower.");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Assertions.Expect(first.GetByTestId("number-entries")).ToHaveTextAsync("1 report entry today");

        Assert.True(await first.EvaluateAsync<bool>("() => window.sameLoad === true"));
        Assert.True(await office.EvaluateAsync<bool>("() => window.sameLoad === true"));

        // Who is in the room, each name a way to the child's page.
        await poplar.GetByText("Children", new() { Exact = true }).ClickAsync();
        await Assertions.Expect(poplar.GetByTestId("attendance-child")).ToHaveCountAsync(7);
        await Assertions.Expect(poplar.GetByTestId("attendance-child").First).ToContainTextAsync("Here since");
        await poplar.GetByRole(AriaRole.Link, new() { Name = "Ava Tester" }).ClickAsync();
        await office.WaitForURLAsync(WebUrl($"/app/children/{place.Ava}"));
    }

    [Fact]
    public async Task InFrenchOnAPhone_TheRoomOverItsRatioFitsTheScreen()
    {
        var place = await CalgaryAsync(sevenAreIn: true);
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "attendance-french", Role.Director, place.Organisation.Id, place.Organisation.CentreId);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.Users.SingleAsync(u => u.Email == directorEmail)).Language = "fr";
            await db.SaveChangesAsync();
        }

        var page = await SignedInAsync(directorEmail, new() { ViewportSize = new() { Width = 390, Height = 844 } });
        await Assertions.Expect(page.GetByTestId("number-children")).ToHaveTextAsync("Enfants présents : 7 sur 7");
        await Assertions.Expect(page.GetByTestId("number-rooms")).ToHaveTextAsync("Salles au ratio dépassé : 1 sur 2");
        await FitsAsync(page);

        await page.GetByTestId("number-rooms").ClickAsync();
        await page.WaitForURLAsync(WebUrl($"/app/attendance?centre={place.Organisation.CentreId}"));
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Présences", Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("attendance-state")).ToHaveTextAsync(["Personne ici pour l'instant", "Ratio dépassé"]);
        await Assertions.Expect(page.GetByTestId("attendance-finding")).ToContainTextAsync("Alta. Reg. 143/2008");
        await page.GetByText("Enfants", new() { Exact = true }).Last.ClickAsync();
        await Assertions.Expect(page.GetByTestId("attendance-child").First).ToBeVisibleAsync();
        await FitsAsync(page);
    }

    [Fact]
    public async Task AnEducator_HasNeitherThePageNorTheNumbers()
    {
        var place = await CalgaryAsync();
        var page = await SignedInAsync(await TestAccounts.CreateAccountAsync(fixture, "attendance-educator", Role.Educator, place.Organisation.Id, place.Organisation.CentreId));

        await Assertions.Expect(page.GetByTestId("centre-name")).ToHaveTextAsync(place.Organisation.CentreName);
        await Assertions.Expect(page.GetByTestId("centre-numbers")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("centre-numbers-loading")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Attendance", Exact = true })).ToHaveCountAsync(0);

        await page.GotoAsync(WebUrl("/app/attendance"));
        await page.WaitForURLAsync(url => url.Contains("/app/not-allowed"));
        await Assertions.Expect(page.GetByTestId("attendance-room")).ToHaveCountAsync(0);
    }

    private static async Task FitsAsync(IPage page) =>
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"), "The page is wider than the screen.");

    private static async Task SignInToPoplarAsync(IPage tablet, string staffName)
    {
        await tablet.Locator("#staff-sign-in").SelectOptionAsync(new SelectOptionValue { Label = staffName });
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Poplar" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("staff-in-room").Filter(new() { HasText = staffName })).ToBeVisibleAsync();
    }

    private sealed record Place(TestOrganisation Organisation, Guid Ava);

    /// <summary>
    /// A Calgary daycare with an out-of-school room and Poplar's seven two-year-olds, who usually come
    /// every day, so that they are expected whatever day the test runs on.
    /// </summary>
    /// <param name="sevenAreIn">True when all seven came in a minute ago, with one educator.</param>
    private async Task<Place> CalgaryAsync(bool sevenAreIn = false)
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Attendance");
        var made = DateTimeOffset.UtcNow;
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var centre = await db.Centres.SingleAsync(c => c.Id == organisation.CentreId);
        centre.Province = Provinces.Alberta;
        centre.TimeZoneId = "America/Edmonton";
        Room Room(string name, AgeGroup ageGroup, int capacity) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = name,
            AgeGroup = ageGroup, LicensedCapacity = capacity, CreatedAtUtc = made,
        };
        var poplar = Room("Poplar", AgeGroup.DayCare19MonthsTo2Years, 12);
        var children = FirstNames.Select(name => new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = poplar.Id,
            FirstName = name, LastName = "Tester", DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-28)), CreatedAtUtc = made,
        }).ToList();
        var staff = new[] { "Grace Mensah", "Tess Laurier" }.Select(name => new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = name, Kind = StaffKind.Employee, CreatedAtUtc = made,
        }).ToList();
        db.AddRange(poplar, Room("After school", AgeGroup.OutOfSchoolCare, 30));
        db.AddRange(children);
        db.AddRange(staff);
        foreach (var child in children)
        {
            var week = new ChildSchedule
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, StartsOn = DateOnly.FromDateTime(DateTime.Today.AddMonths(-1)),
                RecordedAtUtc = made, RecordedByName = "Test",
            };
            foreach (var day in Enum.GetValues<DayOfWeek>())
            {
                week.Set(day, (TimeOnly.MinValue, new TimeOnly(23, 0)));
            }
            db.Add(week);
        }
        if (sevenAreIn)
        {
            AttendanceEvent Event(AttendanceKind kind, Guid? child = null, Guid? member = null) => new()
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = poplar.Id, Kind = kind,
                ChildId = child, StaffMemberId = member, OccurredAtUtc = made, ReceivedAtUtc = made,
            };
            db.Add(Event(AttendanceKind.StaffSignedIn, member: staff[0].Id));
            db.AddRange(children.Select(c => Event(AttendanceKind.ChildCheckedIn, child: c.Id)));
        }
        await db.SaveChangesAsync();
        return new Place(organisation, children[0].Id);
    }

    private async Task<IPage> SignedInAsync(string email, BrowserNewContextOptions? device = null)
    {
        device ??= new();
        device.IgnoreHTTPSErrors = true;
        var page = await (await browser.NewContextAsync(device)).NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
        return page;
    }

    private async Task<IPage> UnlockedTabletAsync(string directorEmail, string centreName)
    {
        var page = await SignedInAsync(directorEmail);
        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Staff member").SelectOptionAsync(new SelectOptionValue { Label = $"Grace Mensah ({centreName})" });
        await page.GetByLabel("New PIN").FillAsync("2468");
        await page.GetByLabel("The same PIN again").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Set PIN" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("tablets-status")).ToHaveTextAsync("PIN set.");
        await page.GetByLabel("Tablet name").FillAsync("Poplar tablet");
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
