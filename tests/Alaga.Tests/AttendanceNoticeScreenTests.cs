using System.Globalization;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// What a family says about their child's day (gaps in the plan, task 2), in a real browser: a parent's
/// phone, the classroom tablet and the office side by side. A child who is away, someone named for one
/// day, a call nobody answered and what a director wrote down each show on the other screens by
/// themselves. The times staff are asked at are unit tests: these pass at any time of day.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AttendanceNoticeScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task AParentSaysTheirChildIsAway_TheTabletAndTheOfficeShowIt_AndTheyTakeItBack()
    {
        var place = await SavedPlaceAsync("NoticeAway");
        var today = await TodayAsync();
        var office = await SignedInAsync(place.DirectorEmail);
        await office.GotoAsync(WebUrl("/app/attendance"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(office.GetByTestId("children-others")).ToHaveTextAsync("2 not here yet");
        await office.GetByTestId("attendance-room").GetByText("Children", new() { Exact = true }).ClickAsync();
        var tablet = await UnlockedTabletAsync(place);
        var iris = Row(tablet, "Iris Novak");
        await Assertions.Expect(iris.GetByTestId("child-status")).ToHaveTextAsync("Not here yet");

        // From the child's page to the form, by its link.
        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl($"/app/family/{place.Iris}"));
        await phone.GetByTestId("family-tell-link").ClickAsync();
        await phone.WaitForURLAsync(WebUrl($"/app/family/{place.Iris}/tell"));
        await phone.GetByLabel("First day away").FillAsync(Iso(today));
        await phone.GetByLabel("Sick").CheckAsync();
        await phone.GetByLabel("Anything the staff should know").FillAsync("A fever since last night");
        await FitsAsync(phone);
        await phone.GetByRole(AriaRole.Button, new() { Name = "Tell the centre" }).ClickAsync();
        await phone.WaitForURLAsync(WebUrl($"/app/family/{place.Iris}/tell?done=told"));
        await Assertions.Expect(phone.GetByTestId("tell-done")).ToHaveTextAsync($"Thank you. The staff at NoticeAway Main see it now: Away on {Long(today)}.");
        await Assertions.Expect(phone.GetByTestId("family-told")).ToContainTextAsync("Sick. A fever since last night.");
        await FitsAsync(phone);

        // On the tablet and in the office by themselves.
        await Assertions.Expect(iris.GetByTestId("child-status")).ToHaveTextAsync("Away today");
        await Assertions.Expect(iris.GetByTestId("child-notice")).ToContainTextAsync("Away today. Sick. A fever since last night.");
        await Assertions.Expect(iris.GetByTestId("child-notice")).ToContainTextAsync("Petra Novak on their page");
        await Assertions.Expect(iris.GetByTestId("follow-up-button")).ToHaveCountAsync(0);
        await Assertions.Expect(office.GetByTestId("children-others")).ToHaveTextAsync("1 not here yet, 1 absent");
        var inOffice = office.GetByTestId("attendance-child").Filter(new() { HasText = "Iris Novak" });
        await Assertions.Expect(inOffice.GetByTestId("attendance-child-status")).ToHaveTextAsync("Away today");
        await Assertions.Expect(inOffice.GetByTestId("attendance-child-said")).ToContainTextAsync("A fever since last night. Petra Novak on their page");

        // Their own page says so as well, and lets them take it back.
        await phone.GotoAsync(WebUrl($"/app/family/{place.Iris}"));
        await Assertions.Expect(phone.GetByTestId("family-today-status")).ToHaveTextAsync("Away today");
        await Assertions.Expect(phone.GetByTestId("family-today-said")).ToContainTextAsync("Sick. A fever since last night.");
        await FitsAsync(phone);
        await phone.GetByTestId("family-tell-link").ClickAsync();
        await phone.GetByRole(AriaRole.Button, new() { Name = $"Away on {Long(today)}: take it back" }).ClickAsync();
        await phone.WaitForURLAsync(WebUrl($"/app/family/{place.Iris}/tell?done=back"));
        await Assertions.Expect(phone.GetByTestId("tell-done")).ToHaveTextAsync("It's taken back. The staff at NoticeAway Main see that now.");
        await Assertions.Expect(phone.GetByTestId("family-told")).ToHaveCountAsync(0);
        await Assertions.Expect(iris.GetByTestId("child-status")).ToHaveTextAsync("Not here yet");
        await Assertions.Expect(iris.GetByTestId("child-notice")).ToHaveCountAsync(0);
        await Assertions.Expect(office.GetByTestId("children-others")).ToHaveTextAsync("2 not here yet");

        // Another family's child is nobody they can speak for.
        await phone.GotoAsync(WebUrl($"/app/family/{place.Theo}/tell"));
        await Assertions.Expect(phone.GetByTestId("tell-not-found")).ToHaveTextAsync("There's no child here that you can see.");
        await Assertions.Expect(phone.GetByTestId("tell-form")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task SomeoneAParentNamesForToday_IsAskedForTheirPhotoId_AndTakesTheChildHome()
    {
        var place = await SavedPlaceAsync("NoticePickup");
        var today = await TodayAsync();
        var tablet = await UnlockedTabletAsync(place);
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Iris Novak" }).ClickAsync();
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Check out Iris Novak" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("pickup-name")).ToHaveTextAsync(["Petra Novak"]);

        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl($"/app/family/{place.Iris}/tell"));
        await phone.GetByRole(AriaRole.Link, new() { Name = "Another pickup" }).ClickAsync();
        await phone.GetByLabel("Their full name").FillAsync("Annika Berg");
        await phone.GetByLabel("Who they are to Iris").FillAsync("Family friend");
        await phone.GetByLabel("Their phone number").FillAsync("416-555-0130");
        await phone.GetByLabel("Day", new() { Exact = true }).FillAsync(Iso(today));
        await FitsAsync(phone);
        await phone.GetByRole(AriaRole.Button, new() { Name = "Tell the centre" }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("tell-done")).ToHaveTextAsync(
            $"Thank you. The staff at NoticePickup Main see it now: Annika Berg (Family friend) picks up on {Long(today)}.");

        // The list that is open on the tablet has her now, first, and says what to do with someone new.
        var annika = tablet.GetByTestId("pickup-person").First;
        await Assertions.Expect(annika.GetByTestId("pickup-name")).ToHaveTextAsync("Annika Berg");
        await Assertions.Expect(annika.GetByTestId("pickup-status")).ToHaveTextAsync("May pick up today only, as Petra Novak said");
        await Assertions.Expect(annika.GetByTestId("pickup-check-id")).ToHaveTextAsync("Check their photo ID");
        await Assertions.Expect(tablet.GetByTestId("pickup-person")).ToHaveCountAsync(2);
        await Assertions.Expect(Row(tablet, "Iris Novak").GetByTestId("child-notice")).ToContainTextAsync("Annika Berg (Family friend) picks up today. 416-555-0130.");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Release Iris Novak to Annika Berg" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToContainTextAsync("Annika Berg");
        await Assertions.Expect(tablet.GetByTestId("entry-refused")).ToHaveCountAsync(0);

        await phone.GotoAsync(WebUrl($"/app/family/{place.Iris}"));
        await Assertions.Expect(phone.GetByTestId("family-today-status")).ToContainTextAsync("Left the centre at");
        // Too late to name anyone else for today.
        await phone.GotoAsync(WebUrl($"/app/family/{place.Iris}/tell?what=pickup"));
        await phone.GetByLabel("Their full name").FillAsync("Bob Reyes");
        await phone.GetByLabel("Who they are to Iris").FillAsync("Uncle");
        await phone.GetByLabel("Day", new() { Exact = true }).FillAsync(Iso(today));
        await phone.GetByRole(AriaRole.Button, new() { Name = "Tell the centre" }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("tell-problem")).ToBeVisibleAsync();
        await Assertions.Expect(phone.GetByLabel("Their full name")).ToHaveValueAsync("Bob Reyes");
    }

    [Fact]
    public async Task NobodyAnswered_ThenTheParentCallsBack_StaffWriteBothDownOnTheTablet()
    {
        var place = await SavedPlaceAsync("NoticeCall");
        var today = await TodayAsync();
        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl($"/app/family/{place.Iris}"));
        await phone.WaitForFunctionAsync("() => document.querySelector('family-today')?.request");
        var tablet = await UnlockedTabletAsync(place);
        var iris = Row(tablet, "Iris Novak");

        await tablet.GetByRole(AriaRole.Button, new() { Name = "Find out about Iris Novak" }).ClickAsync();
        var panel = tablet.GetByTestId("follow-up");
        await Assertions.Expect(panel.GetByTestId("follow-up-person")).ToHaveTextAsync(["Petra Novak Mother 416-555-0101"]);
        await Assertions.Expect(panel.GetByRole(AriaRole.Button, new() { Name = "Save" })).ToBeDisabledAsync();
        await panel.GetByLabel("Nobody answered").CheckAsync();
        await Assertions.Expect(panel.GetByLabel("When you tried")).ToHaveValueAsync(new System.Text.RegularExpressions.Regex("^[0-9]{2}:[0-9]{2}$"));
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Assertions.Expect(panel).ToHaveCountAsync(0);
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToContainTextAsync("Saved for Iris Novak: Nobody answered at ");
        await Assertions.Expect(iris.GetByTestId("child-notice")).ToContainTextAsync("Written down by Grace Mensah");
        // The family sees that the centre tried, on the page they have open.
        await Assertions.Expect(phone.GetByTestId("family-today-said")).ToContainTextAsync("The centre tried to reach you at ");

        // She calls back: sick until tomorrow. What staff add for each other isn't hers to read.
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Find out about Iris Novak" }).ClickAsync();
        await panel.GetByLabel("Not coming today").CheckAsync();
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Assertions.Expect(panel.GetByTestId("follow-up-problem")).ToHaveTextAsync("Choose why the child is away.");
        await panel.GetByLabel("Why").SelectOptionAsync(new SelectOptionValue { Label = "Sick" });
        await panel.GetByLabel("Last day away").FillAsync(Iso(today.AddDays(1)));
        await panel.GetByLabel("Who said so").SelectOptionAsync(new SelectOptionValue { Label = "Petra Novak (Mother)" });
        await panel.GetByLabel("Anything else, for staff only").FillAsync("Sounded tired");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Assertions.Expect(iris.GetByTestId("child-status")).ToHaveTextAsync("Away today");
        var away = iris.GetByTestId("child-notice").Filter(new() { HasText = "Away until" });
        await Assertions.Expect(away).ToContainTextAsync($"Away until {Short(today.AddDays(1))}. Sick. Sounded tired.");
        await Assertions.Expect(away).ToContainTextAsync("written down by Grace Mensah");
        await Assertions.Expect(phone.GetByTestId("family-today-status")).ToHaveTextAsync($"Away until {Short(today.AddDays(1))}");
        await Assertions.Expect(phone.GetByTestId("family-today")).Not.ToContainTextAsync("Sounded tired");
        await FitsAsync(phone);
    }

    [Fact]
    public async Task TheOffice_WritesDownWhatItHeard_AndTakesItBack()
    {
        var place = await SavedPlaceAsync("NoticeOffice");
        var today = await TodayAsync();
        var office = await SignedInAsync(place.DirectorEmail);
        await office.GotoAsync(WebUrl($"/app/children/{place.Iris}"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(office.GetByTestId("notices-none")).ToHaveTextAsync("Nobody said anything about today or the days to come.");

        // An absence that began the day before, written down once somebody called.
        var form = office.GetByTestId("notice-form");
        await form.GetByLabel("First day away").FillAsync(Iso(today.AddDays(-1)));
        await form.GetByLabel("Last day away").FillAsync(Iso(today.AddDays(3)));
        await form.GetByRole(AriaRole.Button, new() { Name = "Write it down" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("notices-problem")).ToHaveTextAsync("Choose why the child is away.");
        await form.GetByLabel("Why").SelectOptionAsync(new SelectOptionValue { Label = "Vacation" });
        await form.GetByLabel("Who said so").SelectOptionAsync(new SelectOptionValue { Label = "Petra Novak" });
        await form.GetByRole(AriaRole.Button, new() { Name = "Write it down" }).ClickAsync();
        var absence = $"Away from {Long(today.AddDays(-1))} to {Long(today.AddDays(3))}";
        await Assertions.Expect(office.GetByTestId("notices-status")).ToHaveTextAsync($"Written down: {absence}.");
        await Assertions.Expect(office.GetByTestId("notices-problem")).ToHaveCountAsync(0);
        await Assertions.Expect(office.GetByTestId("child-notice")).ToContainTextAsync("Vacation.");
        await Assertions.Expect(office.GetByTestId("child-notice")).ToContainTextAsync("Petra Novak by phone");

        // Someone new for a day, as only a manager may.
        await form.GetByLabel("Another pickup").CheckAsync();
        await form.GetByLabel("Day", new() { Exact = true }).FillAsync(Iso(today.AddDays(4)));
        await form.GetByLabel("Who picks Iris up").FillAsync("Annika Berg");
        await form.GetByLabel("Who they are to Iris").FillAsync("Family friend");
        await form.GetByLabel("About when they are picked up").FillAsync("15:30");
        await form.GetByLabel("Who said so").SelectOptionAsync(new SelectOptionValue { Label = "Petra Novak" });
        await form.GetByRole(AriaRole.Button, new() { Name = "Write it down" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("notices-status")).ToHaveTextAsync(
            $"Written down: Annika Berg (Family friend) picks up on {Long(today.AddDays(4))}, at about 3:30 PM.");
        await Assertions.Expect(office.GetByTestId("child-notice")).ToHaveCountAsync(2);

        // Home early: today and the days after are off, and yesterday stays.
        await office.GetByRole(AriaRole.Button, new() { Name = $"{absence}: back today" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("notices-status")).ToHaveTextAsync($"Taken back: {absence}.");
        await Assertions.Expect(office.GetByTestId("child-notice")).ToHaveCountAsync(1);
        await office.GetByTestId("notices-history").GetByText("Everything recorded (2)").ClickAsync();
        await Assertions.Expect(office.GetByTestId("notices-history")).ToContainTextAsync($"Back on {Long(today)}, noted by ");

        // An educator reads it, and leaves it as it is.
        var educator = await SignedInAsync(await TestAccounts.CreateAccountAsync(
            fixture, "NoticeOffice-educator", Role.Educator, place.Organisation.Id, place.Organisation.CentreId));
        await educator.GotoAsync(WebUrl($"/app/children/{place.Iris}"));
        await Assertions.Expect(educator.GetByTestId("child-notice")).ToContainTextAsync("Annika Berg (Family friend)");
        await Assertions.Expect(educator.GetByTestId("notice-form")).ToHaveCountAsync(0);
        await Assertions.Expect(educator.GetByTestId("child-notices").GetByRole(AriaRole.Button)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task InFrench_TheFormFitsAPhone_AndSaysWhatIsMissing()
    {
        var place = await SavedPlaceAsync("NoticeFrench");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.Users.SingleAsync(u => u.Email == place.ParentEmail)).Language = "fr";
            await db.SaveChangesAsync();
        }
        var tomorrow = (await TodayAsync()).AddDays(1);
        var phone = await SignedInAsync(place.ParentEmail, Phone());
        foreach (var what in new[] { "away", "late", "pickup" })
        {
            await phone.GotoAsync(WebUrl($"/app/family/{place.Iris}/tell?what={what}"));
            await Assertions.Expect(phone.GetByTestId("tell-form")).ToBeVisibleAsync();
            await FitsAsync(phone);
        }

        // Neither who nor when: the page says so, and keeps what was typed.
        await phone.Locator("#tell-day").FillAsync(Iso(tomorrow));
        await phone.Locator("#tell-note").FillAsync("Elle aura son sac bleu");
        await phone.GetByRole(AriaRole.Button, new() { Name = "Informer le centre" }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("tell-problem")).ToHaveTextAsync("Indiquez qui vient chercher l'enfant, ou vers quelle heure.");
        await Assertions.Expect(phone.Locator("#tell-note")).ToHaveValueAsync("Elle aura son sac bleu");
        await phone.Locator("#tell-time").FillAsync("15:30");
        await phone.GetByRole(AriaRole.Button, new() { Name = "Informer le centre" }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("tell-done")).ToContainTextAsync("15 h 30");
        await FitsAsync(phone);
    }

    private sealed record Place(TestOrganisation Organisation, Guid Iris, Guid Theo, string ParentEmail, string DirectorEmail);

    /// <summary>A centre with one toddler room, an educator, Iris, whose mother signs in, and Theo, of another family. Their usual weeks aren't known.</summary>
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
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Petra Novak", Phone = "416-555-0101", CreatedAtUtc = made,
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
        await db.SaveChangesAsync();
        return new Place(organisation, iris.Id, theo.Id, parentEmail, directorEmail);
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

    private static string Long(DateOnly day) => day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture);

    private static string Short(DateOnly day) => day.ToString("MMMM d", CultureInfo.InvariantCulture);

    private static ILocator Row(IPage tablet, string child) =>
        tablet.GetByTestId("child-row").Filter(new() { Has = tablet.GetByTestId("child-name").GetByText(child, new() { Exact = true }) });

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
        await page.GetByLabel("Tablet name").FillAsync("Busy Bees tablet");
        await page.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));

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
