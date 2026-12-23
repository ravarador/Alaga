using System.Globalization;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.CentreCalendars;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// The calendar of closed days and events (gaps in the plan, task 7), in a real browser: a director fills
/// it and tells the families, and it shows on the parent's phone, the room's tablet and every page of the
/// office that goes by it. Who is told what, and what the hours come to, are database and unit tests.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class CalendarScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Toronto = CentreTime.Zone("America/Toronto");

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
    public async Task ADirectorFillsTheCalendar_AndTellsTheFamilies_AParentAndTheTabletSeeIt_AndHearOfAChange()
    {
        var place = await SavedPlaceAsync("CalendarTold");
        var today = await TodayAsync();
        var (closed, later) = (today.AddDays(3), today.AddDays(4));
        string Day(DateOnly day) => CalendarWords.DayOf(day, today);
        var tablet = await UnlockedTabletAsync(place);
        await Assertions.Expect(tablet.GetByTestId("child-row")).ToHaveCountAsync(1);
        await Assertions.Expect(tablet.GetByTestId("room-calendar-coming")).ToHaveCountAsync(0);

        var office = await SignedInAsync(place.DirectorEmail);
        await office.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Calendar", Exact = true }).ClickAsync();
        await office.WaitForURLAsync(WebUrl("/app/calendar"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("calendar-intro")).ToContainTextAsync("your parent handbook names the holidays you observe");
        await Assertions.Expect(office.GetByTestId("calendar-empty")).ToHaveTextAsync("Nothing is in the calendar yet.");

        // What is missing is said, and what was typed stays.
        var add = office.GetByTestId("calendar-add");
        await add.GetByLabel("Why", Exactly).FillAsync("Staff training");
        await add.GetByRole(AriaRole.Button, new() { Name = "Add it" }).ClickAsync();
        await Assertions.Expect(add.GetByTestId("calendar-problem")).ToHaveTextAsync("Choose the day.");
        await Assertions.Expect(add.GetByLabel("Why", Exactly)).ToHaveValueAsync("Staff training");
        await add.GetByLabel("Day", Exactly).FillAsync(Iso(closed));
        await add.GetByRole(AriaRole.Button, new() { Name = "Add it" }).ClickAsync();
        await Assertions.Expect(add.GetByTestId("calendar-status")).ToHaveTextAsync("It's in the calendar.");
        await Assertions.Expect(add.GetByLabel("Why", Exactly)).ToHaveValueAsync("");
        var training = office.GetByTestId("calendar-row").Filter(new() { HasText = "Staff training" });
        await Assertions.Expect(training.GetByTestId("calendar-when")).ToHaveTextAsync(Day(closed));
        await Assertions.Expect(training.GetByTestId("calendar-what")).ToHaveTextAsync("Closed: Staff training");
        await Assertions.Expect(training.GetByTestId("calendar-told")).ToHaveTextAsync("Families weren't told.");

        // Today the photographer comes, to one of the two rooms.
        await add.GetByTestId("calendar-kind-Event").CheckAsync();
        await add.GetByLabel("Day", Exactly).FillAsync(Iso(today));
        await add.GetByLabel("Starts at").FillAsync("09:00");
        await add.GetByLabel("What it is").FillAsync("Class photos");
        await add.GetByLabel("Good to know").FillAsync("Siblings are welcome");
        await add.GetByLabel("Only some rooms").CheckAsync();
        await add.GetByLabel("Busy Bees").CheckAsync();
        await add.GetByRole(AriaRole.Button, new() { Name = "Add it" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("calendar-row")).ToHaveCountAsync(2);
        await Assertions.Expect(office.GetByTestId("calendar-to-tell-row")).ToHaveTextAsync(
            [$"{Day(today)}: Class photos, 9:00 AM (Only for: Busy Bees)", $"Closed on {Day(closed)}: Staff training"]);

        // Nobody's address is on file for Mila, who is an Owl: the centre has to tell her family another way.
        await office.GetByLabel("Anything to add?").FillAsync("See you soon");
        await office.GetByTestId("calendar-tell").ClickAsync();
        await Assertions.Expect(office.GetByTestId("calendar-status")).ToHaveTextAsync("Told 2 children's families, with 1 email.");
        await Assertions.Expect(office.GetByTestId("calendar-warning")).ToHaveTextAsync("No parent with an email address, so tell them another way: Mila Stone.");
        await Assertions.Expect(office.GetByTestId("calendar-to-tell")).ToHaveCountAsync(0);
        await Assertions.Expect(training.GetByTestId("calendar-told")).ToHaveTextAsync($"Families were told on {Full(today)}.");

        // The parent sees what comes beside her children, today's on Iris's page, and all of it in the calendar.
        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(phone.GetByTestId("family-coming-line")).ToHaveTextAsync(
            [$"{Day(today)}: Class photos, 9:00 AM (Only for: Busy Bees)", $"{Day(closed)}: Closed: Staff training"]);
        await FitsAsync(phone);
        await phone.GotoAsync(WebUrl($"/app/family/{place.Iris}"));
        await Assertions.Expect(phone.GetByTestId("family-today-calendar")).ToHaveTextAsync("Today: Class photos, 9:00 AM");
        await FitsAsync(phone);
        await phone.GotoAsync(WebUrl("/app/family"));
        await phone.GetByTestId("family-calendar-link").ClickAsync();
        await phone.WaitForURLAsync(WebUrl("/app/family/calendar"));
        var days = phone.GetByTestId("family-calendar-day");
        await Assertions.Expect(days).ToHaveCountAsync(2);
        await Assertions.Expect(days.First).ToContainTextAsync("Class photos, 9:00 AM");
        await Assertions.Expect(days.First.GetByTestId("family-calendar-note")).ToHaveTextAsync("Siblings are welcome");
        await Assertions.Expect(days.First.GetByTestId("family-calendar-for")).ToHaveTextAsync("Only for: Busy Bees");
        await Assertions.Expect(days.Last).ToContainTextAsync("Closed: Staff training");
        await FitsAsync(phone);

        // The tablet has both by itself.
        await Assertions.Expect(tablet.GetByTestId("room-calendar")).ToHaveTextAsync("Today: Class photos, 9:00 AM");
        await Assertions.Expect(tablet.GetByTestId("room-calendar-coming")).ToHaveTextAsync($"Coming up: Closed on {Day(closed)}: Staff training");

        // The training moves a day: families hear what it was.
        await training.GetByRole(AriaRole.Button, new() { Name = $"Change Closed on {Day(closed)}: Staff training" }).ClickAsync();
        var form = office.GetByTestId("calendar-coming").GetByTestId("calendar-form");
        await Assertions.Expect(form.GetByLabel("Why", Exactly)).ToHaveValueAsync("Staff training");
        await Assertions.Expect(form.GetByLabel("Day", Exactly)).ToHaveValueAsync(Iso(closed));
        // With both forms open, each says what is missing in it, and nothing about the other.
        await add.GetByRole(AriaRole.Button, new() { Name = "Add it" }).ClickAsync();
        await Assertions.Expect(add.GetByTestId("calendar-problem")).ToHaveTextAsync("Choose the day.");
        await Assertions.Expect(form.GetByTestId("calendar-problem")).ToHaveCountAsync(0);
        await form.GetByLabel("Why", Exactly).FillAsync("");
        await form.GetByRole(AriaRole.Button, new() { Name = "Save the change" }).ClickAsync();
        await Assertions.Expect(form.GetByTestId("calendar-problem")).ToBeVisibleAsync();
        await Assertions.Expect(add.GetByTestId("calendar-problem")).ToHaveCountAsync(0);
        await form.GetByLabel("Why", Exactly).FillAsync("Staff training");
        await form.GetByLabel("Day", Exactly).FillAsync(Iso(later));
        await form.GetByRole(AriaRole.Button, new() { Name = "Save the change" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("calendar-coming").GetByTestId("calendar-status")).ToHaveTextAsync("Changed.");
        await Assertions.Expect(training.GetByTestId("calendar-told")).ToHaveTextAsync($"Families were told on {Full(today)}. It has changed since.");
        var toTell = office.GetByTestId("calendar-to-tell-row");
        await Assertions.Expect(toTell).ToContainTextAsync($"Changed: Closed on {Day(later)}: Staff training");
        await Assertions.Expect(toTell).ToContainTextAsync($"Before: Closed on {Day(closed)}: Staff training");
        await Assertions.Expect(tablet.GetByTestId("room-calendar-coming")).ToHaveTextAsync($"Coming up: Closed on {Day(later)}: Staff training");
        await office.GetByTestId("calendar-tell").ClickAsync();
        await Assertions.Expect(office.GetByTestId("calendar-status")).ToHaveTextAsync("Told 2 children's families, with 1 email.");

        // Then it is off. Everybody heard at the door, so nothing is sent.
        await training.GetByRole(AriaRole.Button, new() { Name = $"Remove Closed on {Day(later)}: Staff training" }).ClickAsync();
        await office.GetByTestId("confirm-remove").ClickAsync();
        await Assertions.Expect(office.GetByTestId("calendar-status")).ToHaveTextAsync($"Taken out of the calendar: Closed on {Day(later)}: Staff training.");
        await Assertions.Expect(toTell).ToContainTextAsync($"No longer planned: Closed on {Day(later)}: Staff training");
        await office.GetByTestId("calendar-known").ClickAsync();
        await Assertions.Expect(office.GetByTestId("calendar-status")).ToHaveTextAsync("Noted. Nothing was sent.");
        await Assertions.Expect(office.GetByTestId("calendar-to-tell")).ToHaveCountAsync(0);
        await Assertions.Expect(tablet.GetByTestId("room-calendar-coming")).ToHaveCountAsync(0);
        await phone.ReloadAsync();
        await Assertions.Expect(days).ToHaveCountAsync(1);

        // Keeping it isn't a parent's.
        await phone.GotoAsync(WebUrl("/app/calendar"));
        await phone.WaitForURLAsync(url => url.Contains("/app/not-allowed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhileTheCentreIsClosed_EveryPageThatPlansOrShowsTheDaySaysSo()
    {
        var place = await SavedPlaceAsync("CalendarClosed");
        var today = await TodayAsync();
        // Long enough that all of this week and of the next, which the schedule opens on, are in it.
        await SavedDayAsync(place, new(CalendarKind.Closed, today.AddDays(-6), today.AddDays(13), "Burst pipe", IsUnplanned: true));
        const string closedToday = "Closed today: Burst pipe";

        var office = await SignedInAsync(place.DirectorEmail);
        await Assertions.Expect(office.GetByTestId("centre-calendar")).ToHaveTextAsync(closedToday);
        await FitsAsync(office);
        await office.GetByTestId("centre-calendar").GetByRole(AriaRole.Link).ClickAsync();
        await office.WaitForURLAsync(WebUrl($"/app/calendar?centre={place.Organisation.CentreId}"));
        await Assertions.Expect(office.GetByTestId("calendar-row")).ToContainTextAsync(
            "Nobody saw it coming. If it put the children at risk, it is a serious occurrence too: report it under Safety.");
        await office.GotoAsync(WebUrl("/app/attendance"));
        await Assertions.Expect(office.GetByTestId("attendance-calendar")).ToHaveTextAsync(closedToday);
        foreach (var (page, days) in new[] { ("/app/schedule", 5), ("/app/planner", 5), ("/app/menus", 7) })
        {
            await office.GotoAsync(WebUrl(page));
            await Assertions.Expect(office.GetByTestId("calendar-note")).ToHaveTextAsync(Enumerable.Repeat("Closed: Burst pipe", days));
            await FitsAsync(office);
        }

        // A parent reads it before anything else about the day, and can't say that Iris comes late.
        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl($"/app/family/{place.Iris}"));
        await Assertions.Expect(phone.GetByTestId("family-today-status")).ToHaveTextAsync(closedToday);
        await Assertions.Expect(phone.GetByTestId("family-today-calendar")).ToHaveCountAsync(0);
        await Assertions.Expect(phone.GetByTestId("family-today-nothing")).ToHaveCountAsync(0);
        await FitsAsync(phone);

        // The tablet says it too, over a room nobody is expected in.
        var tablet = await UnlockedTabletAsync(place);
        await Assertions.Expect(tablet.GetByTestId("room-calendar")).ToHaveTextAsync(closedToday);
    }

    [Fact]
    public async Task TheProvincesHolidays_AreAddedTogether()
    {
        var place = await SavedPlaceAsync("CalendarHolidays");
        var ahead = HolidayList.Ahead(Provinces.Ontario, await TodayAsync());
        var (inLaw, chosen) = (ahead.Count(h => h.IsPublic), ahead.First(h => !h.IsPublic));
        var office = await SignedInAsync(place.DirectorEmail, Phone());
        await office.GotoAsync(WebUrl("/app/calendar"));
        await IsReadyAsync(office);
        await FitsAsync(office);

        // Those the law makes holidays are ticked; the others are up to the centre.
        var holidays = office.GetByTestId("calendar-holiday");
        await Assertions.Expect(holidays).ToHaveCountAsync(ahead.Count);
        await Assertions.Expect(office.Locator("[data-testid=calendar-holiday]:checked")).ToHaveCountAsync(inLaw);
        await office.GetByLabel(chosen.Name).CheckAsync();
        await office.GetByTestId("calendar-add-holidays").ClickAsync();
        await Assertions.Expect(office.GetByTestId("calendar-status")).ToHaveTextAsync("The holidays are in the calendar.");
        await Assertions.Expect(office.GetByTestId("calendar-row")).ToHaveCountAsync(inLaw + 1);
        await Assertions.Expect(office.GetByTestId("calendar-to-tell-row")).ToHaveCountAsync(inLaw + 1);
        await Assertions.Expect(holidays).ToHaveCountAsync(ahead.Count - inLaw - 1);
        await FitsAsync(office);
    }

    [Fact]
    public async Task InFrench_TheDirectorAndTheParent_ReadAndActInFrench()
    {
        var place = await SavedPlaceAsync("CalendarFrench");
        var today = await TodayAsync();
        // A holiday is kept by its English name.
        await SavedDayAsync(place, new(CalendarKind.Closed, today.AddDays(30), null, "Good Friday"));
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            await db.Users.Where(u => u.Email == place.ParentEmail || u.Email == place.DirectorEmail).ExecuteUpdateAsync(users => users.SetProperty(u => u.Language, "fr"));
        }
        var office = await SignedInAsync(place.DirectorEmail, Phone());
        await office.GotoAsync(WebUrl("/app/calendar"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.Locator("h1")).ToHaveTextAsync("Calendrier");
        await Assertions.Expect(office.GetByTestId("calendar-what")).ToHaveTextAsync("Fermé : Vendredi saint");
        await FitsAsync(office);
        var add = office.GetByTestId("calendar-add");
        await add.GetByRole(AriaRole.Button, new() { Name = "Ajouter", Exact = true }).ClickAsync();
        await Assertions.Expect(add.GetByTestId("calendar-problem")).ToHaveTextAsync("Choisissez le jour.");
        await add.GetByTestId("calendar-kind-ClosesEarly").CheckAsync();
        await add.GetByTestId("calendar-first").FillAsync(Iso(today));
        await add.GetByTestId("calendar-ends").FillAsync("13:30");
        await add.GetByTestId("calendar-title").FillAsync("Tempête");
        await add.GetByTestId("calendar-unplanned").CheckAsync();
        await Assertions.Expect(add.GetByTestId("calendar-unplanned-hint")).ToBeVisibleAsync();
        await FitsAsync(office);
        await add.GetByTestId("calendar-save").ClickAsync();
        await Assertions.Expect(office.GetByTestId("calendar-status")).ToHaveTextAsync("C'est dans le calendrier.");
        await office.GetByTestId("calendar-tell").ClickAsync();
        await Assertions.Expect(office.GetByTestId("calendar-status")).ToHaveTextAsync("Avis envoyé. Destinataires : les familles de 2 enfants (1 courriel).");
        await Assertions.Expect(office.GetByTestId("calendar-warning")).ToHaveTextAsync("Aucun parent ou tuteur avec une adresse courriel, à avertir autrement : Mila Stone.");

        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl("/app/family/calendar"));
        await Assertions.Expect(phone.Locator("h1")).ToHaveTextAsync("Calendrier");
        await Assertions.Expect(phone.GetByTestId("family-calendar-day").First).ToContainTextAsync("Ferme à 13 h 30 : Tempête");
        await Assertions.Expect(phone.GetByTestId("family-calendar-day").Last).ToContainTextAsync("Fermé : Vendredi saint");
        await FitsAsync(phone);
        await phone.GotoAsync(WebUrl($"/app/family/{place.Iris}"));
        await Assertions.Expect(phone.GetByTestId("family-today-calendar")).ToHaveTextAsync("Ferme à 13 h 30 aujourd'hui : Tempête");
        await FitsAsync(phone);
    }

    private sealed record Place(TestOrganisation Organisation, Guid Iris, string ParentEmail, string DirectorEmail);

    /// <summary>A centre with an educator and two rooms: Iris is a Busy Bee, whose mother signs in and gets emails, and Mila is an Owl, whose family isn't on file.</summary>
    private async Task<Place> SavedPlaceAsync(string name)
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, name);
        var parentEmail = await TestAccounts.CreateAccountAsync(fixture, $"{name}-parent", Role.Parent, organisation.Id, organisation.CentreId);
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"{name}-director", Role.Director, organisation.Id, organisation.CentreId);
        var made = DateTimeOffset.UtcNow;
        Room Room(string named, AgeGroup group) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = named, AgeGroup = group, LicensedCapacity = 15, CreatedAtUtc = made,
        };
        Child Child(string first, string last, Room room) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-28)), CreatedAtUtc = made,
        };
        var (bees, owls) = (Room("Busy Bees", AgeGroup.Toddler), Room("Owls", AgeGroup.Preschool));
        var (iris, mila) = (Child("Iris", "Novak", bees), Child("Mila", "Stone", owls));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var petra = new Contact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Petra Novak", Email = parentEmail, CreatedAtUtc = made,
            UserId = (await db.Users.SingleAsync(u => u.Email == parentEmail)).Id,
        };
        db.AddRange(bees, owls, iris, mila, petra);
        db.Add(new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = made,
        });
        db.Add(new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = iris.Id, ContactId = petra.Id, Relationship = "Mother",
            IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = made,
        });
        await db.SaveChangesAsync();
        return new Place(organisation, iris.Id, parentEmail, directorEmail);
    }

    /// <summary>A day in the calendar for the whole centre, put in an hour ago.</summary>
    private async Task SavedDayAsync(Place place, CalendarInput input)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Add(new CalendarDay
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Organisation.CentreId, Kind = input.Kind,
            FirstDay = input.FirstDay!.Value, LastDay = input.LastDay ?? input.FirstDay.Value, Title = input.Title!, IsUnplanned = input.IsUnplanned,
            CreatedAtUtc = DateTimeOffset.UtcNow.AddHours(-1), CreatedByName = "Dana Director",
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Today in Toronto. In the last three minutes of the day the test waits for the next one, so it doesn't end on another day.</summary>
    private static async Task<DateOnly> TodayAsync()
    {
        var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Toronto).DateTime;
        var left = TimeSpan.FromDays(1) - now.TimeOfDay;
        if (left < TimeSpan.FromMinutes(3))
        {
            await Task.Delay(left + TimeSpan.FromSeconds(1));
            now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Toronto).DateTime;
        }
        return DateOnly.FromDateTime(now);
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Full(DateOnly day) => day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    private static LocatorGetByLabelOptions Exactly => new() { Exact = true };

    private static Task IsReadyAsync(IPage page) => Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();

    private static async Task FitsAsync(IPage page) =>
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"), "The page is wider than the screen.");

    private static BrowserNewContextOptions Phone() => new() { ViewportSize = new() { Width = 390, Height = 844 } };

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

    /// <summary>The Busy Bees' tablet, unlocked by Grace.</summary>
    private async Task<IPage> UnlockedTabletAsync(Place place)
    {
        var page = await SignedInAsync(place.DirectorEmail);
        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Staff member").SelectOptionAsync(new SelectOptionValue { Label = $"Grace Mensah ({place.Organisation.CentreName})" });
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
        await IsReadyAsync(page);
        await page.GetByTestId("room-tab").Filter(new() { HasText = "Busy Bees" }).ClickAsync();
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
