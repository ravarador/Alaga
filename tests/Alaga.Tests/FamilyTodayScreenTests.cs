using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// The families' live screen (decision 2026-12-22), in a real browser: a classroom tablet and a
/// parent's phone side by side. What an educator logs, corrects or removes shows on the phone by
/// itself; the page says so when it can't keep up, and stops for someone who may no longer see the
/// child.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class FamilyTodayScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Toronto = CentreTime.Zone("America/Toronto");
    private static readonly string TurnedPhoto = Path.Combine(AppContext.BaseDirectory, "TestData", "phone-photo-turned.jpg");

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
    public async Task WhatTheTabletLogs_ShowsOnTheParentsPhoneByItself()
    {
        var place = await SavedPlaceAsync("LiveDay");
        var now = await PastMidnightAsync();
        var asleep = now.TimeOfDay > TimeSpan.FromMinutes(40) ? now.AddMinutes(-40) : now.Date;

        // The parent opens the app and taps their child: a link followed in the page, not a page load.
        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl("/app/family"));
        await phone.GetByTestId("family-child").GetByRole(AriaRole.Link).ClickAsync();
        await phone.WaitForURLAsync(WebUrl($"/app/family/{place.Iris}"));
        var (status, lines) = (phone.GetByTestId("family-today-status"), phone.GetByTestId("family-today-line"));
        await Assertions.Expect(status).ToHaveTextAsync("Not checked in today");
        await Assertions.Expect(phone.GetByTestId("family-today-nothing")).ToBeVisibleAsync();
        await Assertions.Expect(phone.GetByTestId("family-today-following")).ToBeVisibleAsync();
        // Gone after a reload, so the end of the test can tell that nobody pressed one.
        await phone.EvaluateAsync("() => { window.sameLoad = true; }");

        var tablet = await UnlockedTabletAsync(place);
        await tablet.GetByTestId("room-tab").Filter(new() { HasText = "Busy Bees" }).ClickAsync();
        foreach (var name in new[] { "Iris Novak", "Theo Brandt" })
        {
            await tablet.GetByRole(AriaRole.Button, new() { Name = $"Check in {name}" }).ClickAsync();
        }
        await Assertions.Expect(status).ToContainTextAsync("At the centre since");
        await Assertions.Expect(lines).ToHaveCountAsync(1);
        await Assertions.Expect(lines).ToContainTextAsync("Checked in.");
        await Assertions.Expect(phone.GetByTestId("family-today-nothing")).ToHaveCountAsync(0);

        // Asleep, then awake: the same line, with the new words.
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Iris Novak" }).ClickAsync();
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Add an entry" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("report-seen-at-once")).ToHaveTextAsync("The family sees this as soon as it's saved.");
        await tablet.GetByLabel("What", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Nap" });
        await tablet.GetByLabel("Fell asleep").FillAsync($"{asleep:HH:mm}");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        var nap = lines.Filter(new() { HasTextRegex = new("Asleep since|Napped") });
        await Assertions.Expect(nap).ToContainTextAsync($"Asleep since {Clock(asleep)}.");
        await tablet.GetByRole(AriaRole.Button, new() { NameRegex = new("^Change the nap at ") }).ClickAsync();
        await tablet.GetByLabel("Woke").FillAsync($"{now:HH:mm}");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Save the change" }).ClickAsync();
        await Assertions.Expect(nap).ToContainTextAsync($"Napped {Clock(asleep)} to {Clock(now)}");
        await Assertions.Expect(lines).ToHaveCountAsync(2);

        // Lunch for the whole group: each family sees its own child's.
        foreach (var name in new[] { "Iris Novak", "Theo Brandt" })
        {
            await tablet.GetByLabel($"Select {name}").CheckAsync();
        }
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Add to the report of selected" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("report-seen-at-once")).ToHaveTextAsync("Each family sees this as soon as it's saved.");
        await tablet.GetByLabel("What", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Meal" });
        await tablet.GetByLabel("Which meal").SelectOptionAsync(new SelectOptionValue { Label = "Lunch" });
        await tablet.GetByLabel("How much was eaten").SelectOptionAsync(new SelectOptionValue { Label = "Most" });
        await tablet.GetByLabel("Food (optional)").FillAsync("pasta");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Save for 2 children" }).ClickAsync();
        await Assertions.Expect(lines.First).ToContainTextAsync("Lunch: pasta. Ate most.");
        await Assertions.Expect(lines).ToHaveCountAsync(3);

        // Logged for the wrong child: gone from the phone too.
        await tablet.GetByRole(AriaRole.Button, new() { NameRegex = new("^Remove the meal at ") }).ClickAsync();
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Yes, remove" }).ClickAsync();
        await Assertions.Expect(phone.GetByText("Lunch: pasta.")).ToHaveCountAsync(0);
        await Assertions.Expect(lines).ToHaveCountAsync(2);

        // A photo of Iris, which her family agreed to, and one with Theo, whose family hasn't answered.
        await TakePhotoAsync(tablet, "Painting", "Iris Novak");
        await Assertions.Expect(lines.First).ToContainTextAsync("Painting");
        var picture = lines.Filter(new() { HasText = "Painting" }).Locator("img");
        await phone.WaitForFunctionAsync("img => img.complete && img.naturalWidth > 0", await picture.ElementHandleAsync());
        await TakePhotoAsync(tablet, "At the easel together", "Iris Novak", "Theo Brandt");

        await tablet.GetByRole(AriaRole.Button, new() { Name = "Check out Iris Novak" }).ClickAsync();
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Release Iris Novak to Petra Novak" }).ClickAsync();
        await Assertions.Expect(status).ToContainTextAsync("Left the centre at");
        await Assertions.Expect(lines.First).ToContainTextAsync("Checked out.");
        await Assertions.Expect(lines).ToHaveCountAsync(4);
        await Assertions.Expect(phone.GetByTestId("family-today")).Not.ToContainTextAsync("easel");
        await Assertions.Expect(phone.GetByTestId("family-today")).Not.ToContainTextAsync("Theo");
        await Assertions.Expect(phone.GetByTestId("family-today")).Not.ToContainTextAsync("Grace");
        await Assertions.Expect(phone.GetByTestId("family-today")).Not.ToContainTextAsync("Petra");
        Assert.True(await phone.EvaluateAsync<bool>("() => window.sameLoad === true"));
        // Where the page asks for news says no to another family's child, and no answer is kept on the phone.
        foreach (var (child, expected) in new[] { (place.Iris, "200"), (place.Theo, "404") })
        {
            var answer = await phone.EvaluateAsync<string[]>(
                "path => fetch(path).then(answer => [`${answer.status}`, answer.headers.get('Cache-Control')])", $"/app/family/{child}/today");
            Assert.Equal(expected, answer[0]);
            Assert.Contains("no-store", answer[1]);
        }
        await FitsAsync(phone);

        // The photo leads to its place further down, where the family can like it, and the page still keeps up.
        await picture.ClickAsync();
        var likes = phone.GetByTestId("family-photo").Filter(new() { HasText = "Painting" });
        await Assertions.Expect(likes.GetByRole(AriaRole.Button, new() { NameRegex = new("^Like ") })).ToBeInViewportAsync();
        await Assertions.Expect(phone.GetByTestId("family-today-following")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task WithoutAConnectionThePageSaysSo_AndCatchesUpWhenItIsBack()
    {
        var place = await SavedPlaceAsync("LiveOffline");
        var phone = await OpenChildAsync(place);
        await LogAsync(place, place.Iris, AttendanceKind.ChildCheckedIn);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            // Nothing tells the page about a row written like this, so it shows only once the page asks anew.
            db.Add(Note(place, place.Iris, "Built a tall tower."));
            await db.SaveChangesAsync();
        }

        // Every question fails from here on, as with no signal. "online" makes the page ask now.
        await phone.RouteAsync("**/today?*", route => route.AbortAsync("internetdisconnected"));
        await phone.EvaluateAsync("() => window.dispatchEvent(new Event('online'))");
        await Assertions.Expect(phone.GetByTestId("family-today-offline")).ToHaveTextAsync("No connection right now. What you see may be out of date.");
        await Assertions.Expect(phone.GetByTestId("family-today-following")).ToBeHiddenAsync();
        await Assertions.Expect(phone.GetByTestId("family-today-status")).ToHaveTextAsync("Not checked in today");

        await phone.UnrouteAsync("**/today?*");
        await phone.EvaluateAsync("() => window.dispatchEvent(new Event('online'))");
        await Assertions.Expect(phone.GetByTestId("family-today-line")).ToHaveCountAsync(2);
        await Assertions.Expect(phone.GetByTestId("family-today-line").First).ToContainTextAsync("Built a tall tower.");
        await Assertions.Expect(phone.GetByTestId("family-today-following")).ToBeVisibleAsync();
        await Assertions.Expect(phone.GetByTestId("family-today-offline")).ToBeHiddenAsync();

        // Again, with nothing new when it's back: the page knows at once, not only when something is logged.
        await phone.RouteAsync("**/today?*", route => route.AbortAsync("internetdisconnected"));
        await phone.EvaluateAsync("() => window.dispatchEvent(new Event('online'))");
        await Assertions.Expect(phone.GetByTestId("family-today-offline")).ToBeVisibleAsync();
        await phone.UnrouteAsync("**/today?*");
        await phone.EvaluateAsync("() => window.dispatchEvent(new Event('online'))");
        await Assertions.Expect(phone.GetByTestId("family-today-following")).ToBeVisibleAsync();
        await Assertions.Expect(phone.GetByTestId("family-today-line")).ToHaveCountAsync(2);
    }

    [Fact]
    public async Task OutOfSight_ThePageAsksNothing_AndCatchesUpWhenTheParentIsBack()
    {
        var place = await SavedPlaceAsync("LiveHidden");
        var phone = await OpenChildAsync(place);
        var asked = 0;
        phone.Request += (_, request) => asked += request.Url.Contains("/today?") ? 1 : 0;

        // The parent switches to another app. A browser test can't, so the page is told that it can't be seen.
        await SeenAsync(phone, "hidden");
        await LogAsync(place, place.Iris, AttendanceKind.ChildCheckedIn);
        await phone.WaitForTimeoutAsync(3_000);
        Assert.Equal(0, asked);
        await Assertions.Expect(phone.GetByTestId("family-today-status")).ToHaveTextAsync("Not checked in today");

        await SeenAsync(phone, "visible");
        await Assertions.Expect(phone.GetByTestId("family-today-status")).ToContainTextAsync("At the centre since");
        Assert.NotEqual(0, asked);

        static Task SeenAsync(IPage page, string state) => page.EvaluateAsync(
            "state => { Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => state }); document.dispatchEvent(new Event('visibilitychange')); }", state);
    }

    [Fact]
    public async Task FromOneChildStraightToAnother_ThePageFollowsTheSecond()
    {
        var place = await SavedPlaceAsync("LiveSiblings");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var petra = await db.ChildContacts.SingleAsync(l => l.ChildId == place.Iris);
            db.Add(new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = place.Theo, ContactId = petra.ContactId, Relationship = "Mother",
                IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var phone = await OpenChildAsync(place);

        // As when someone holds the browser's Back button and picks the other child's page.
        await phone.RunAndWaitForRequestAsync(
            () => phone.EvaluateAsync("path => Blazor.navigateTo(path)", $"/app/family/{place.Theo}"),
            request => request.Url.Contains($"/app/family/{place.Theo}/today?"));
        await Assertions.Expect(phone.GetByTestId("child-name")).ToHaveTextAsync("Theo Brandt");
        await Assertions.Expect(phone.GetByTestId("family-today-following")).ToBeVisibleAsync();
        await LogAsync(place, place.Theo, AttendanceKind.ChildCheckedIn);
        await phone.EvaluateAsync("() => window.dispatchEvent(new Event('online'))");
        await Assertions.Expect(phone.GetByTestId("family-today-status")).ToContainTextAsync("At the centre since");
    }

    [Fact]
    public async Task AGuardianWhoMayNoLongerSeeTheChild_GetsNothingNew()
    {
        var place = await SavedPlaceAsync("LiveRestricted");
        var phone = await OpenChildAsync(place);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var link = await db.ChildContacts.SingleAsync(l => l.ChildId == place.Iris);
            (link.IsGuardian, link.Pickup, link.PickupNote) = (true, PickupPermission.MayNotPickUp, "Court order (test)");
            await db.SaveChangesAsync();
        }

        var tablet = await UnlockedTabletAsync(place);
        await tablet.GetByTestId("room-tab").Filter(new() { HasText = "Busy Bees" }).ClickAsync();
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Iris Novak" }).ClickAsync();

        await Assertions.Expect(phone.GetByTestId("family-today-stopped")).ToContainTextAsync("This page has stopped updating.");
        await Assertions.Expect(phone.GetByTestId("family-today-status")).ToHaveTextAsync("Not checked in today");
        await phone.GetByTestId("family-today-stopped").GetByRole(AriaRole.Link, new() { Name = "Reload the page" }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("child-not-found")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task NoAnswerForTooLong_ThePageSaysThatItHasNoConnection_AndCatchesUp()
    {
        var place = await SavedPlaceAsync("LiveSilent");
        var phone = await OpenChildAsync(place);

        // A signal so weak that the question leaves and nothing comes back.
        await phone.Clock.InstallAsync();
        await phone.RouteAsync("**/today?*", _ => Task.CompletedTask);
        await phone.RunAndWaitForRequestAsync(
            () => phone.EvaluateAsync("() => window.dispatchEvent(new Event('online'))"), request => request.Url.Contains("/today?"));
        await Assertions.Expect(phone.GetByTestId("family-today-following")).ToBeVisibleAsync();
        await phone.Clock.FastForwardAsync(45_000);
        await Assertions.Expect(phone.GetByTestId("family-today-offline")).ToBeVisibleAsync();

        await phone.UnrouteAllAsync();
        await phone.Clock.FastForwardAsync(5_000);
        await Assertions.Expect(phone.GetByTestId("family-today-following")).ToBeVisibleAsync();
        await Assertions.Expect(phone.GetByTestId("family-today-offline")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task SignedOutInAnotherTab_ThePageStops_AndReloadingAsksToSignIn()
    {
        var place = await SavedPlaceAsync("LiveSignedOut");
        var phone = await OpenChildAsync(place);

        var otherTab = await phone.Context.NewPageAsync();
        await otherTab.GotoAsync(WebUrl("/app/family"));
        // On a phone "Sign out" is behind their initials.
        await otherTab.GetByRole(AriaRole.Button, new() { Name = "Test LiveSignedOut-parent" }).ClickAsync();
        await otherTab.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
        await otherTab.WaitForURLAsync(url => !url.Contains("/app"));

        await phone.EvaluateAsync("() => window.dispatchEvent(new Event('online'))");
        await phone.GetByTestId("family-today-stopped").GetByRole(AriaRole.Link, new() { Name = "Reload the page" }).ClickAsync();
        await phone.WaitForURLAsync(url => url.Contains("/signin"));
    }

    [Fact]
    public async Task InFrench_TheDayFitsAPhone()
    {
        var place = await SavedPlaceAsync("LiveFrench");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.Users.SingleAsync(u => u.Email == place.ParentEmail)).Language = "fr";
            await db.SaveChangesAsync();
        }
        var phone = await OpenChildAsync(place);
        await Assertions.Expect(phone.GetByTestId("family-today-status")).ToHaveTextAsync("Aucune arrivée notée aujourd'hui");
        await Assertions.Expect(phone.GetByTestId("family-today-nothing")).ToHaveTextAsync(
            "Les repas, les siestes, les photos et le reste de la journée s'affichent ici dès que le personnel les note.");
        await FitsAsync(phone);

        var tablet = await UnlockedTabletAsync(place);
        await tablet.GetByTestId("room-tab").Filter(new() { HasText = "Busy Bees" }).ClickAsync();
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Iris Novak" }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("family-today-status")).ToContainTextAsync("Au centre depuis");
        await Assertions.Expect(phone.GetByTestId("family-today-line")).ToContainTextAsync("Arrivée.");
        await Assertions.Expect(phone.GetByTestId("family-today-following")).ToHaveTextAsync("Cette page se met à jour automatiquement.");
        await FitsAsync(phone);
    }

    private sealed record Place(TestOrganisation Organisation, Guid Room, Guid Iris, Guid Theo, string ParentEmail, string DirectorEmail);

    /// <summary>A centre with one toddler room, an educator, Iris, whose mother signs in and agreed to photos, and Theo, whose family has no account and wasn't asked.</summary>
    private async Task<Place> SavedPlaceAsync(string name)
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, name);
        var parentEmail = await TestAccounts.CreateAccountAsync(fixture, $"{name}-parent", Role.Parent, organisation.Id, organisation.CentreId);
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"{name}-director", Role.Director, organisation.Id, organisation.CentreId);
        var made = DateTimeOffset.UtcNow;
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = made,
        };
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-28)), CreatedAtUtc = made,
        };
        var (iris, theo) = (Child("Iris", "Novak"), Child("Theo", "Brandt"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var petra = new Contact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Petra Novak", CreatedAtUtc = made,
            UserId = (await db.Users.SingleAsync(u => u.Email == parentEmail)).Id,
        };
        db.AddRange(room, iris, theo, petra);
        db.Add(new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = made,
        });
        db.Add(new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = iris.Id, ContactId = petra.Id, Relationship = "Mother",
            IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = made,
        });
        db.Add(new PhotoConsent { Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = iris.Id, IsGiven = true, GivenBy = "Petra Novak", RecordedAtUtc = made });
        await db.SaveChangesAsync();
        return new Place(organisation, room.Id, iris.Id, theo.Id, parentEmail, directorEmail);
    }

    /// <summary>Writes an attendance event as another web server would: nothing tells the open pages of this one.</summary>
    private async Task LogAsync(Place place, Guid childId, AttendanceKind kind)
    {
        var at = DateTimeOffset.UtcNow;
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Add(new AttendanceEvent
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Organisation.CentreId, Kind = kind,
            ChildId = childId, RoomId = place.Room, OccurredAtUtc = at, ReceivedAtUtc = at,
        });
        await db.SaveChangesAsync();
    }

    private static ReportEntry Note(Place place, Guid childId, string text)
    {
        var at = DateTimeOffset.UtcNow;
        return new ReportEntry
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Organisation.CentreId, ChildId = childId,
            Kind = ReportEntryKind.Note, Text = text, OccurredAtUtc = at, ReceivedAtUtc = at,
        };
    }

    /// <summary>Now in Toronto. Just after midnight a nap has no room to start and end today, so the test waits it out: two minutes at most.</summary>
    private static async Task<DateTime> PastMidnightAsync()
    {
        var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Toronto).DateTime;
        if (now.TimeOfDay < TimeSpan.FromMinutes(2))
        {
            await Task.Delay(TimeSpan.FromMinutes(2) - now.TimeOfDay);
            now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Toronto).DateTime;
        }
        return now;
    }

    private static string Clock(DateTime local) => local.ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Takes a photo of exactly these children on the tablet.</summary>
    private static async Task TakePhotoAsync(IPage tablet, string caption, params string[] children)
    {
        foreach (var name in new[] { "Iris Novak", "Theo Brandt" })
        {
            await tablet.GetByLabel($"Select {name}").SetCheckedAsync(children.Contains(name));
        }
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Add a photo of selected" }).ClickAsync();
        var form = tablet.GetByTestId("photo-form");
        await FileInputs.ChooseAsync(form.GetByLabel("Take or choose the photo"), TurnedPhoto);
        await Assertions.Expect(form.GetByTestId("photo-chosen")).ToHaveTextAsync("phone-photo-turned.jpg");
        await form.GetByLabel("Caption (optional)").FillAsync(caption);
        await form.GetByRole(AriaRole.Button, new() { Name = "Save the photo" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("photo-form")).ToHaveCountAsync(0);
    }

    private static async Task FitsAsync(IPage page) =>
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"), "The page is wider than the screen.");

    private static BrowserNewContextOptions Phone() => new() { ViewportSize = new() { Width = 390, Height = 844 } };

    /// <summary>The parent's phone on Iris's page, once it keeps up by itself.</summary>
    private async Task<IPage> OpenChildAsync(Place place)
    {
        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl($"/app/family/{place.Iris}"));
        await Assertions.Expect(phone.GetByTestId("family-today")).ToBeVisibleAsync();
        await phone.WaitForFunctionAsync("() => document.querySelector('family-today')?.request");
        return phone;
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

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
