using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 18, in a real browser at a Calgary out-of-school room: the office page of a
/// child, a classroom tablet, the director's Attendance and a parent's phone side by side. The
/// director records that Aiden may leave for school, and the tablet offers it at once; whoever left
/// that way reads so everywhere; and once the permission has ended, the tablet offers it no more. The
/// child's page in French fits a phone.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class LeavingScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task OnceAParentAllowedIt_TheTabletLetsAChildLeaveForSchool_AndEveryoneReadsWhere()
    {
        var place = await SavedPlaceAsync("Leaving");
        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl($"/app/family/{place.Aiden}"));
        var tablet = await UnlockedTabletAsync(place);
        foreach (var name in new[] { "Aiden Murray", "Lina Park", "Zoe Osman" })
        {
            await tablet.GetByRole(AriaRole.Button, new() { Name = $"Check in {name}" }).ClickAsync();
        }
        var attendance = await SignedInAsync(place.DirectorEmail);
        await attendance.GotoAsync(WebUrl("/app/attendance"));
        await Assertions.Expect(attendance.GetByTestId("children-in")).ToHaveTextAsync("3 of 3 children in");

        // Aiden's check-out is open on the tablet. Nobody has allowed him to go alone, so it offers only his mother.
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Check out Aiden Murray" }).ClickAsync();
        var panel = tablet.GetByTestId("check-out");
        await Assertions.Expect(panel.GetByTestId("pickup-name")).ToHaveTextAsync("Beth Murray");
        await Assertions.Expect(panel.GetByTestId("may-leave")).ToHaveCountAsync(0);

        // The director records what his mother signed.
        var office = await SignedInAsync(place.DirectorEmail);
        await office.GotoAsync(WebUrl($"/app/children/{place.Aiden}"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var section = office.GetByTestId("child-leaving");
        await Assertions.Expect(section.GetByTestId("leaving-none")).ToHaveTextAsync("Aiden Murray leaves only with someone on their pickup list.");
        await section.GetByRole(AriaRole.Button, new() { Name = "Record the permission" }).ClickAsync();
        await Assertions.Expect(section.GetByTestId("leaving-problems").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(
            ["Enter the time the parent allowed.", "Enter who in the family said so, and how."]);
        await section.GetByLabel("About when they leave").FillAsync("08:20");
        await section.GetByLabel("What staff should know").FillAsync("Grace walks him to the school next door");
        await section.GetByLabel("Who in the family allowed it, and how").FillAsync("Beth Murray, on the enrolment form");
        await section.GetByRole(AriaRole.Button, new() { Name = "Record the permission" }).ClickAsync();
        await Assertions.Expect(section.GetByTestId("leaving-status")).ToHaveTextAsync("The permission is recorded.");
        await Assertions.Expect(section.GetByTestId("leaving-problems")).ToHaveCountAsync(0);
        await Assertions.Expect(section.GetByTestId("leaving-permission")).ToContainTextAsync("Leaves for school at about 8:20 AM");
        await Assertions.Expect(section.GetByTestId("leaving-permission")).ToContainTextAsync("Allowed by Beth Murray, on the enrolment form. Recorded ");
        await Assertions.Expect(section.GetByLabel("Who in the family allowed it, and how")).ToHaveValueAsync("");

        // The open panel has it by itself, and he goes.
        await Assertions.Expect(panel.GetByTestId("may-leave-text")).ToHaveTextAsync("Leaves for school at about 8:20 AM");
        await Assertions.Expect(panel.GetByTestId("may-leave-how")).ToHaveTextAsync("Grace walks him to the school next door");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Aiden Murray left for school" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Aiden Murray left for school.");
        await Assertions.Expect(Row(tablet, "Aiden Murray").GetByTestId("child-status")).ToContainTextAsync("Left for school at ");

        // The others together: Zoe's father allowed it, and nobody has for Lina.
        await tablet.GetByLabel("Select Zoe Osman").CheckAsync();
        await tablet.GetByLabel("Select Lina Park").CheckAsync();
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Selected left for school" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Left for school: 1 child. Still checked in, because no parent allowed it: Lina Park.");
        await Assertions.Expect(Row(tablet, "Lina Park").GetByTestId("child-status")).ToContainTextAsync("Here since");
        await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);
        await Assertions.Expect(tablet.GetByTestId("entry-refused")).ToHaveCountAsync(0);

        await Assertions.Expect(attendance.GetByTestId("children-in")).ToHaveTextAsync("1 of 3 children in");
        await Assertions.Expect(attendance.GetByTestId("children-others")).ToHaveTextAsync("2 left for school");
        await attendance.GetByTestId("attendance-room").GetByText("Children", new() { Exact = true }).ClickAsync();
        await Assertions.Expect(attendance.GetByTestId("attendance-child").Filter(new() { HasText = "Aiden Murray" }).GetByTestId("attendance-child-status")).ToContainTextAsync("Left for school at ");
        await Assertions.Expect(phone.GetByTestId("family-today-status")).ToContainTextAsync("Left for school at ");
        await Assertions.Expect(phone.GetByTestId("family-today-line").First).ToContainTextAsync("Left for school.");

        // He changes schools. Ending it asks who said so, too.
        await section.GetByRole(AriaRole.Button, new() { Name = "End this permission" }).ClickAsync();
        await section.GetByRole(AriaRole.Button, new() { Name = "End it" }).ClickAsync();
        await Assertions.Expect(section.GetByTestId("leaving-problems")).ToHaveTextAsync("Enter who in the family said so, and how.");
        await section.GetByLabel("Who in the family said it has ended, and how").FillAsync("Beth Murray, by phone");
        await section.GetByRole(AriaRole.Button, new() { Name = "End it" }).ClickAsync();
        await Assertions.Expect(section.GetByTestId("leaving-status")).ToHaveTextAsync("The permission has ended.");
        await Assertions.Expect(section.GetByTestId("leaving-none")).ToBeVisibleAsync();
        await section.GetByText("Everything recorded (2)").ClickAsync();
        await Assertions.Expect(section.GetByTestId("leaving-history").GetByRole(AriaRole.Listitem).First).ToContainTextAsync("No longer leaves for school. Said by Beth Murray, by phone. Recorded ");

        // Back after school, he goes home with his mother and not otherwise.
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Aiden Murray" }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("family-today-status")).ToContainTextAsync("At the centre since");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Check out Aiden Murray" }).ClickAsync();
        await Assertions.Expect(panel.GetByTestId("may-leave")).ToHaveCountAsync(0);
        await panel.GetByRole(AriaRole.Button, new() { Name = "Release Aiden Murray to Beth Murray" }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("family-today-status")).ToContainTextAsync("Left the centre at");

        await office.GotoAsync(WebUrl("/app/audit"));
        var log = office.GetByTestId("audit-log");
        await Assertions.Expect(log).ToContainTextAsync("Attendance: Aiden Murray left for school");
        await Assertions.Expect(log).ToContainTextAsync("Leaving without a pickup person allowed: Aiden Murray");
        await Assertions.Expect(log).ToContainTextAsync("Leaving without a pickup person ended: Aiden Murray");
    }

    [Fact]
    public async Task InFrenchOnAPhone_TheChildsPageFits_WithThePermissionAndAWeekOfTwoVisitsADay()
    {
        var place = await SavedPlaceAsync("LeavingFrench");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.Users.SingleAsync(u => u.Email == place.DirectorEmail)).Language = "fr";
            await db.SaveChangesAsync();
        }
        var page = await SignedInAsync(place.DirectorEmail, Phone());
        await page.GotoAsync(WebUrl($"/app/children/{place.Zoe}"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();

        var section = page.GetByTestId("child-leaving");
        await Assertions.Expect(section.GetByRole(AriaRole.Heading, new() { Name = "Départ pour l'école ou seul" })).ToBeVisibleAsync();
        await Assertions.Expect(section.GetByTestId("leaving-permission")).ToContainTextAsync("Part à l'école vers");
        await section.GetByRole(AriaRole.Button, new() { Name = "Mettre fin à cette permission" }).ClickAsync();
        await Assertions.Expect(section.GetByTestId("leaving-ending")).ToBeVisibleAsync();
        await FitsAsync(page);

        var week = page.GetByTestId("child-usual-week");
        await week.GetByLabel("Vient deux fois par jour, avant et après l'école").CheckAsync();
        await Assertions.Expect(week.GetByLabel("lundi : revient")).ToBeVisibleAsync();
        await FitsAsync(page);
    }

    /// <summary>Nothing makes the page wider than the screen; if something does, the failure names it.</summary>
    private static async Task FitsAsync(IPage page) => Assert.Empty(await page.EvaluateAsync<string[]>(
        """
        () => document.documentElement.scrollWidth <= innerWidth ? [] : [...document.querySelectorAll('body *')]
            .filter(e => e.getBoundingClientRect().right > innerWidth).map(e => e.outerHTML.slice(0, 160))
        """));

    private static ILocator Row(IPage tablet, string child) => tablet.GetByTestId("child-row").Filter(new() { HasText = child });

    private static BrowserNewContextOptions Phone() => new() { ViewportSize = new() { Width = 390, Height = 844 } };

    private sealed record Place(TestOrganisation Organisation, Guid Aiden, Guid Zoe, string ParentEmail, string DirectorEmail);

    /// <summary>
    /// A Calgary centre whose one room is for school-age children, who are expected every day so that the
    /// numbers hold whatever day the test runs on: Aiden, whose mother signs in and picks him up, Lina, and
    /// Zoe, whose father has allowed her to leave for school.
    /// </summary>
    private async Task<Place> SavedPlaceAsync(string name)
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, name);
        var parentEmail = await TestAccounts.CreateAccountAsync(fixture, $"{name}-parent", Role.Parent, organisation.Id, organisation.CentreId);
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"{name}-director", Role.Director, organisation.Id, organisation.CentreId);
        var made = DateTimeOffset.UtcNow.AddMinutes(-1);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var centre = await db.Centres.SingleAsync(c => c.Id == organisation.CentreId);
        (centre.Province, centre.TimeZoneId) = (Provinces.Alberta, "America/Edmonton");
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Homework Club",
            AgeGroup = AgeGroup.OutOfSchoolCare, LicensedCapacity = 30, CreatedAtUtc = made,
        };
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddYears(-7)), CreatedAtUtc = made,
        };
        var (aiden, lina, zoe) = (Child("Aiden", "Murray"), Child("Lina", "Park"), Child("Zoe", "Osman"));
        var beth = new Contact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Beth Murray", CreatedAtUtc = made,
            UserId = (await db.Users.SingleAsync(u => u.Email == parentEmail)).Id,
        };
        db.AddRange(room, aiden, lina, zoe, beth, new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = made,
        }, new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = aiden.Id, ContactId = beth.Id, Relationship = "Mother",
            IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = made,
        }, new LeavingPermission
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, ChildId = zoe.Id, LeavesFor = LeavingFor.School, IsGiven = true,
            LeavesAt = new(8, 20), How = "Sees herself onto the yellow bus at the corner", GivenBy = "Yusuf Osman, by email", RecordedAtUtc = made, RecordedByName = "Test",
        });
        foreach (var child in new[] { aiden, lina, zoe })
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
        await db.SaveChangesAsync();
        return new Place(organisation, aiden.Id, zoe.Id, parentEmail, directorEmail);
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

    private async Task<IPage> UnlockedTabletAsync(Place place)
    {
        var page = await SignedInAsync(place.DirectorEmail);
        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Staff member").SelectOptionAsync(new SelectOptionValue { Label = $"Grace Mensah ({place.Organisation.CentreName})" });
        await page.GetByLabel("New PIN").FillAsync("2468");
        await page.GetByLabel("The same PIN again").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Set PIN" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("tablets-status")).ToHaveTextAsync("PIN set.");
        await page.GetByLabel("Tablet name").FillAsync("Homework Club tablet");
        await page.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));

        await page.GetByLabel("Grace Mensah").CheckAsync();
        await page.GetByLabel("Your PIN").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet/home"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
