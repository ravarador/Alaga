using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using SkiaSharp;
using ZXing;

namespace Alaga.Tests;

/// <summary>
/// Gaps in the plan, task 3, in a real browser: the tablet at a centre's door, a parent's phone, which
/// reads the code off a picture of the tablet's screen, and the tablet in the child's room, side by side.
/// What only a real phone can show, its camera and its own browser, is in "Waiting on Ravni".
/// </summary>
[Collection(AspireAppCollection.Name)]
public class DoorScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private IPlaywright playwright = null!;
    private IBrowser browser = null!;

    public async Task InitializeAsync()
    {
        Assert.Equal(0, Microsoft.Playwright.Program.Main(["install", "chromium"]));
        playwright = await Playwright.CreateAsync();
        // "Back" finds the page as it was left, as in anyone's browser: Playwright turns that off.
        browser = await playwright.Chromium.LaunchAsync(new() { Args = ["--no-proxy-server"], IgnoreDefaultArgs = ["--disable-back-forward-cache"] });
    }

    public async Task DisposeAsync()
    {
        await browser.DisposeAsync();
        playwright.Dispose();
    }

    [Fact]
    public async Task AParentScansTheCodeAtTheDoor_SignsIn_ChecksTheirChildIn_AndTakesThemHome()
    {
        var place = await SavedPlaceAsync("DoorScan");
        var tablet = await UnlockedTabletAsync(place);
        var iris = Row(tablet, "Iris Novak");
        await Assertions.Expect(iris.GetByTestId("child-status")).ToHaveTextAsync("Not here yet");

        // The director turns it on, and the tablet at the door offers it.
        var door = await SignedInAsync(place.DirectorEmail, Tablet());
        await door.GotoAsync(WebUrl("/app/tablets"));
        await Assertions.Expect(door.GetByTestId("parents-check-in")).ToContainTextAsync("Off: only staff check children in and out here.");
        await door.GetByRole(AriaRole.Button, new() { Name = $"Turn it on for {place.Organisation.CentreName}" }).ClickAsync();
        await Assertions.Expect(door.GetByTestId("tablets-status")).ToHaveTextAsync("Parents can check their children in and out themselves now.");
        await Assertions.Expect(door.GetByTestId("parents-check-in")).ToContainTextAsync("On. \"Parents: check in or out\" on a tablet here shows a code.");
        await RegisterAsync(door, "Front door");
        await door.GetByTestId("open-door").ClickAsync();
        await door.WaitForURLAsync(WebUrl("/tablet/door"));

        // The phone reads the code and opens its link. A parent who isn't signed in does that first, and is asked to stay so.
        var address = await ScannedAsync(door);
        Assert.Matches($"^{Regex.Escape(WebUrl("/door/"))}[0-9A-Z]{{8}}$", address);
        var phone = await NewPageAsync(Phone());
        await phone.GotoAsync(address);
        await Assertions.Expect(phone.GetByLabel("Keep me signed in")).ToBeCheckedAsync();
        await phone.GetByLabel("Email").FillAsync(place.ParentEmail);
        await phone.GetByLabel("Password").FillAsync(DemoData.Password);
        await phone.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await phone.WaitForURLAsync(address);
        await Assertions.Expect(phone.GetByRole(AriaRole.Heading, new() { Name = place.Organisation.CentreName })).ToBeVisibleAsync();
        await Assertions.Expect(phone.GetByTestId("door-in")).ToContainTextAsync("Not here yet");
        await Assertions.Expect(phone.Locator("body")).Not.ToContainTextAsync("Theo");
        await FitsAsync(phone);
        await phone.GetByRole(AriaRole.Button, new() { Name = "Check in Iris" }).ClickAsync();
        await phone.WaitForURLAsync(WebUrl("/door?done=true"));
        await Assertions.Expect(phone.GetByTestId("door-done")).ToHaveTextAsync(new Regex(@"^\s*Iris Novak\s+Here since \d+:\d\d [AP]M\s*$"));
        await FitsAsync(phone);

        // The room's tablet has her at once, with her mother's name.
        await Assertions.Expect(iris.GetByTestId("child-status")).ToHaveTextAsync(new Regex(@"^Here since \d+:\d\d [AP]M, checked in by Petra Novak$"));

        // In the afternoon they scan it again, signed in already.
        await phone.GotoAsync(await ScannedAsync(door));
        await Assertions.Expect(phone.GetByTestId("door-in")).ToHaveCountAsync(0);
        await phone.GetByRole(AriaRole.Button, new() { Name = "Check out Iris" }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("door-done")).ToContainTextAsync("Gone home at");
        await Assertions.Expect(iris.GetByTestId("child-status")).ToHaveTextAsync(new Regex(@"^Gone home at \d+:\d\d [AP]M, checked out by Petra Novak$"));
        await phone.GetByRole(AriaRole.Main).GetByRole(AriaRole.Link, new() { Name = "My children" }).ClickAsync();
        await phone.WaitForURLAsync(WebUrl("/app/family"));
        await Assertions.Expect(phone.GetByTestId("family-door-link")).ToBeVisibleAsync();

        // The director turns it off again: the tablet says so by itself, and the phone's page opens nothing.
        var last = await ScannedAsync(door);
        var office = await SignedInAsync(place.DirectorEmail);
        await office.GotoAsync(WebUrl("/app/tablets"));
        await office.GetByRole(AriaRole.Button, new() { Name = $"Turn it off for {place.Organisation.CentreName}" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("tablets-status")).ToHaveTextAsync("Only staff check children in and out now.");
        await door.EvaluateAsync("() => window.dispatchEvent(new Event('online'))");
        await Assertions.Expect(door.GetByTestId("door-off")).ToHaveTextAsync("At this centre, the staff check children in and out.");
        await phone.GotoAsync(last);
        await Assertions.Expect(phone.GetByTestId("door-problem")).ToHaveTextAsync("That code doesn't work any more, or it isn't from your centre. Scan the one that is on the tablet now.");
        await Assertions.Expect(phone.GetByTestId("door-not-here")).ToHaveTextAsync("The staff check your child in and out at your centre.");
        await phone.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(phone.GetByTestId("family-door-link")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task AParentOfThree_ChoosesWhoIsComingAndWhoIsLeaving_WithTheCodeTypedIn()
    {
        var place = await SavedPlaceAsync("DoorThree", parentsCheckIn: true, siblings: true);
        var door = await AtTheDoorAsync(place);
        var phone = await SignedInAsync(place.ParentEmail, Phone());

        // A phone that doesn't scan: the address under "My children", and the code as the tablet writes it.
        await phone.GotoAsync(WebUrl("/app/family"));
        await phone.GetByTestId("family-door-link").ClickAsync();
        await phone.WaitForURLAsync(WebUrl("/door"));
        await Assertions.Expect(door.GetByTestId("door-address")).ToHaveTextAsync(new Uri(WebUrl("/door")).Authority + "/door");
        await FitsAsync(phone);
        await phone.GetByLabel("The code on the tablet").FillAsync("wrong-code");
        await phone.GetByRole(AriaRole.Button, new() { Name = "Continue" }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("door-problem")).ToContainTextAsync("That code doesn't work any more");
        await phone.GetByLabel("The code on the tablet").FillAsync((await door.GetByTestId("door-typed").InnerTextAsync()).ToLowerInvariant());
        await phone.GetByRole(AriaRole.Button, new() { Name = "Continue" }).ClickAsync();

        var (coming, leaving) = (phone.GetByTestId("door-in"), phone.GetByTestId("door-out"));
        await Assertions.Expect(coming.GetByRole(AriaRole.Checkbox)).ToHaveCountAsync(2);
        await Assertions.Expect(phone.GetByTestId("door-ask-staff")).ToContainTextAsync("Nils doesn't have a room yet. Only staff can do the check-in.");
        await Assertions.Expect(leaving).ToHaveCountAsync(0);
        await FitsAsync(phone);

        // Nobody ticked: the page says so, and stays as they left it.
        foreach (var name in new[] { "Iris Novak", "Otto Novak" })
        {
            await Assertions.Expect(coming.GetByLabel(name)).ToBeCheckedAsync();
            await coming.GetByLabel(name).UncheckAsync();
        }
        await coming.GetByRole(AriaRole.Button, new() { Name = "Check in", Exact = true }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("door-problem")).ToHaveTextAsync("Tick who is coming in.");
        await Assertions.Expect(coming.GetByLabel("Iris Novak")).Not.ToBeCheckedAsync();
        await coming.GetByLabel("Otto Novak").CheckAsync();
        await coming.GetByRole(AriaRole.Button, new() { Name = "Check in", Exact = true }).ClickAsync();
        await phone.WaitForURLAsync(WebUrl("/door?done=true"));
        await Assertions.Expect(phone.GetByTestId("door-done").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(
            [new Regex("Iris Novak\\s+Not here yet"), new Regex("Nils Novak\\s+Not here yet"), new Regex("Otto Novak\\s+Here since")]);

        // The next time, one of them is here and one isn't, so each has a button.
        await phone.GotoAsync(await ScannedAsync(door));
        await Assertions.Expect(coming.GetByRole(AriaRole.Button)).ToHaveTextAsync("Check in Iris");
        await Assertions.Expect(leaving.GetByRole(AriaRole.Button)).ToHaveTextAsync("Check out Otto");
        await leaving.GetByRole(AriaRole.Button).ClickAsync();
        await phone.WaitForURLAsync(WebUrl("/door?done=true"));
        await Assertions.Expect(phone.GetByTestId("door-done").GetByRole(AriaRole.Listitem).Last).ToContainTextAsync("Gone home at");

        // "Back" asks the centre again rather than showing the page as it was.
        await phone.GoBackAsync();
        await Assertions.Expect(leaving).ToHaveCountAsync(0);
        await Assertions.Expect(coming.GetByLabel("Iris Novak")).ToBeCheckedAsync();
        await Assertions.Expect(coming.GetByLabel("Otto Novak")).Not.ToBeCheckedAsync();

        // Staff see what the page is for, and nothing to press.
        var staff = await SignedInAsync(place.DirectorEmail);
        await staff.GotoAsync(await ScannedAsync(door));
        await Assertions.Expect(staff.GetByTestId("door-not-parent")).ToContainTextAsync("This page is for parents, with the account their centre invited them to.");
        await Assertions.Expect(staff.GetByRole(AriaRole.Button, new() { NameRegex = new("^Check (in|out)") })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task TheTabletAtTheDoor_IsLocked_KeepsItsCodeFresh_AndHidesAnOldOne()
    {
        var place = await SavedPlaceAsync("DoorTablet", parentsCheckIn: true);
        var door = await UnlockedTabletAsync(place);
        await door.Context.AddInitScriptAsync("window.kept = []; navigator.wakeLock.request = async kind => { window.kept.push(kind); return { release() {} }; };");
        await door.Clock.InstallAsync();

        // From the open room to the parents' page, which names nobody. "Back" leads to the lock screen, not to the room.
        await door.GetByTestId("open-door").ClickAsync();
        await door.WaitForURLAsync(WebUrl("/tablet/door"));
        await Assertions.Expect(door.GetByTestId("door-scan")).ToBeVisibleAsync();
        await Assertions.Expect(door.Locator("body")).Not.ToContainTextAsync("Grace");
        await door.GoBackAsync();
        await door.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/tablet");
        await Assertions.Expect(door.GetByLabel("Your PIN")).ToBeVisibleAsync();
        await Assertions.Expect(door.GetByTestId("room-tab")).ToHaveCountAsync(0);

        await door.GetByTestId("open-door").ClickAsync();
        await door.WaitForURLAsync(WebUrl("/tablet/door"));
        var (code, offline) = (door.GetByTestId("door-scan"), door.GetByTestId("door-offline"));
        await Assertions.Expect(code).ToBeVisibleAsync();
        Assert.Equal(["screen"], await door.EvaluateAsync<string[]>("() => window.kept"));

        // Every fifteen seconds it asks for the code that counts now.
        await code.EvaluateAsync("drawn => { drawn.dataset.old = 'yes'; }");
        await door.Clock.FastForwardAsync(15_000);
        await Assertions.Expect(door.Locator("[data-testid=door-scan]:not([data-old])")).ToBeVisibleAsync();

        // Without a connection, an old code would only send parents to a page that says so.
        await door.Context.SetOfflineAsync(true);
        await door.Clock.FastForwardAsync(60_000);
        await Assertions.Expect(code).ToBeVisibleAsync();
        await door.Clock.FastForwardAsync(45_000);
        await Assertions.Expect(offline).ToHaveTextAsync("There's no connection, so parents can't check in here now. The staff do it on this tablet.");
        await Assertions.Expect(code).ToBeHiddenAsync();
        await door.Context.SetOfflineAsync(false);
        await Assertions.Expect(code).ToBeVisibleAsync();
        await Assertions.Expect(offline).ToBeHiddenAsync();

        // Taken away from the centre, it goes to its lock screen, which says what to do.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            (await db.ClassroomTablets.SingleAsync(t => t.CentreId == place.Organisation.CentreId)).RevokedAtUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        await door.Clock.FastForwardAsync(15_000);
        await door.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/tablet");
        await Assertions.Expect(door.GetByTestId("open-door")).ToHaveCountAsync(0);
        // And nothing hands out a code to a browser that isn't a tablet.
        var stranger = await NewPageAsync();
        await stranger.GotoAsync(WebUrl("/tablet/door"));
        Assert.Equal("/tablet", new Uri(stranger.Url).AbsolutePath);
        Assert.Equal(404, (await stranger.Context.APIRequest.GetAsync(WebUrl("/tablet/door/code"))).Status);
    }

    [Fact]
    public async Task InFrench_BothPagesFit_AndSayTheSame()
    {
        var place = await SavedPlaceAsync("DoorFrench", parentsCheckIn: true, siblings: true);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            await db.Users.Where(u => u.Email == place.ParentEmail || u.Email == place.DirectorEmail).ExecuteUpdateAsync(users => users.SetProperty(u => u.Language, "fr"));
        }
        var door = await SignedInAsync(place.DirectorEmail, Tablet());
        await door.GotoAsync(WebUrl("/app/tablets"));
        await Assertions.Expect(door.GetByTestId("parents-check-in")).ToContainTextAsync("Activé. Sur une tablette d'ici, « Parents : arrivée ou départ » affiche un code.");
        await door.Locator("#register-name").FillAsync("Entrée");
        await door.GetByRole(AriaRole.Button, new() { Name = "Utiliser cet appareil comme tablette" }).ClickAsync();
        await door.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true", StringComparison.Ordinal));
        // Nobody is signed in on the lock screen, so the tablet keeps a language of its own.
        await door.GetByRole(AriaRole.Button, new() { Name = "Français" }).ClickAsync();
        await Assertions.Expect(door.GetByTestId("open-door")).ToHaveTextAsync("Parents : arrivée ou départ");
        await door.GetByTestId("open-door").ClickAsync();
        await Assertions.Expect(door.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Parents : enregistrez l'arrivée ou le départ de votre enfant");
        // Upright and on its side, all of it is on the screen at once.
        foreach (var (width, height) in new[] { (800, 1280), (1280, 800) })
        {
            await door.SetViewportSizeAsync(width, height);
            await FitsAsync(door);
            Assert.True(await door.EvaluateAsync<bool>("() => document.documentElement.scrollHeight <= innerHeight"), $"The page is longer than a screen of {width} by {height}.");
        }

        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(await ScannedAsync(door));
        await Assertions.Expect(phone.GetByTestId("door-in")).ToContainTextAsync("Qui arrive?");
        await Assertions.Expect(phone.GetByTestId("door-ask-staff")).ToContainTextAsync("Nils n'a pas encore de salle. Seul le personnel peut enregistrer son arrivée.");
        await FitsAsync(phone);
        await phone.GetByRole(AriaRole.Button, new() { Name = "Enregistrer l'arrivée", Exact = true }).ClickAsync();
        await phone.WaitForURLAsync(WebUrl("/door?done=true"));
        await Assertions.Expect(phone.GetByTestId("door-done")).ToContainTextAsync(new Regex(@"Ici depuis \d+\u00a0h\u00a0\d\d"));
        await FitsAsync(phone);
        await phone.GotoAsync(WebUrl("/door/ABCDEFGH"));
        await Assertions.Expect(phone.GetByTestId("door-problem")).ToContainTextAsync("Ce code ne fonctionne plus");
        await FitsAsync(phone);
    }

    private sealed record Place(TestOrganisation Organisation, string ParentEmail, string DirectorEmail);

    /// <summary>
    /// A centre with one toddler room, an educator, Iris, whose mother signs in, and Theo, of another family.
    /// </summary>
    /// <param name="siblings">Iris has a brother in the same room, and one who has no room yet.</param>
    private async Task<Place> SavedPlaceAsync(string name, bool parentsCheckIn = false, bool siblings = false)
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
        Child Child(string first, string last, Room? room) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room?.Id,
            FirstName = first, LastName = last, DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-28)), CreatedAtUtc = made,
        };
        List<Child> hers = [Child("Iris", "Novak", room), .. siblings ? new[] { Child("Otto", "Novak", room), Child("Nils", "Novak", null) } : []];
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        (await db.Centres.SingleAsync(c => c.Id == organisation.CentreId)).ParentsCheckIn = parentsCheckIn;
        var petra = new Contact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Petra Novak", Phone = "416-555-0101", CreatedAtUtc = made,
            UserId = (await db.Users.SingleAsync(u => u.Email == parentEmail)).Id,
        };
        db.AddRange(room, petra, Child("Theo", "Brandt", room));
        db.AddRange(hers);
        db.Add(new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = made,
        });
        // Every day of the week, so they are expected whatever day the test runs.
        foreach (var child in hers)
        {
            db.Add(new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = petra.Id, Relationship = "Mother",
                IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = made,
            });
            var week = new ChildSchedule
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, StartsOn = DateOnly.FromDateTime(DateTime.Today.AddDays(-10)), RecordedAtUtc = made, RecordedByName = "Test director",
            };
            foreach (var day in Enum.GetValues<DayOfWeek>())
            {
                week.Set(day, (new(8, 0), new(17, 0)));
            }
            db.Add(week);
        }
        await db.SaveChangesAsync();
        return new Place(organisation, parentEmail, directorEmail);
    }

    /// <summary>What a phone's camera reads off the tablet's screen.</summary>
    private static async Task<string> ScannedAsync(IPage tablet)
    {
        await Assertions.Expect(tablet.GetByTestId("door-scan")).ToBeVisibleAsync();
        using var picture = SKBitmap.Decode(await tablet.ScreenshotAsync());
        using var seen = picture.Copy(SKColorType.Rgba8888);
        var read = new BarcodeReaderGeneric { Options = { PossibleFormats = [BarcodeFormat.QR_CODE] } }
            .Decode(new RGBLuminanceSource(seen.Bytes, seen.Width, seen.Height, RGBLuminanceSource.BitmapFormat.RGBA32));
        Assert.NotNull(read);
        return read.Text;
    }

    private static ILocator Row(IPage tablet, string child) =>
        tablet.GetByTestId("child-row").Filter(new() { Has = tablet.GetByTestId("child-name").GetByText(child, new() { Exact = true }) });

    private static async Task FitsAsync(IPage page) =>
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"), "The page is wider than the screen.");

    private static BrowserNewContextOptions Phone() => new() { ViewportSize = new() { Width = 390, Height = 844 } };

    private static BrowserNewContextOptions Tablet() => new() { ViewportSize = new() { Width = 1280, Height = 800 } };

    private async Task<IPage> NewPageAsync(BrowserNewContextOptions? device = null)
    {
        device ??= new();
        device.IgnoreHTTPSErrors = true;
        return await (await browser.NewContextAsync(device)).NewPageAsync();
    }

    private async Task<IPage> SignedInAsync(string email, BrowserNewContextOptions? device = null)
    {
        var page = await NewPageAsync(device);
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
        return page;
    }

    private static async Task RegisterAsync(IPage page, string name)
    {
        await page.GetByLabel("Tablet name").FillAsync(name);
        await page.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));
    }

    /// <summary>A tablet that shows the parents' code.</summary>
    private async Task<IPage> AtTheDoorAsync(Place place)
    {
        var page = await SignedInAsync(place.DirectorEmail, Tablet());
        await page.GotoAsync(WebUrl("/app/tablets"));
        await RegisterAsync(page, "Front door");
        await page.GetByTestId("open-door").ClickAsync();
        await page.WaitForURLAsync(WebUrl("/tablet/door"));
        return page;
    }

    /// <summary>The room's tablet, unlocked by Grace, on its one room.</summary>
    private async Task<IPage> UnlockedTabletAsync(Place place)
    {
        var page = await SignedInAsync(place.DirectorEmail);
        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Staff member").SelectOptionAsync(new SelectOptionValue { Label = $"Grace Mensah ({place.Organisation.CentreName})" });
        await page.GetByLabel("New PIN").FillAsync("2468");
        await page.GetByLabel("The same PIN again").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Set PIN" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("tablets-status")).ToHaveTextAsync("PIN set.");
        await RegisterAsync(page, "Busy Bees tablet");

        await page.GetByLabel("Grace Mensah").CheckAsync();
        await page.GetByLabel("Your PIN").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet/home"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await page.GetByTestId("room-tab").Filter(new() { HasText = "Busy Bees" }).ClickAsync();
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
