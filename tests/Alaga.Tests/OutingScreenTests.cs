using System.Globalization;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// Outings and the parents' consent to them (gaps in the plan, task 5), in a real browser: a director
/// plans one, a parent signs on their phone, and the room's tablet shows who may go. What a family is
/// told by email and on their phone, and the limits in time, are database and unit tests.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OutingScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task ADirectorPlansAnOuting_AParentSignsOnTheirPhone_AndTheTabletKnowsWhoMayGo()
    {
        var place = await SavedPlaceAsync("OutingPlanned");
        var today = await TodayAsync();
        var day = today.AddDays(3);
        var tablet = await UnlockedTabletAsync(place);
        await Assertions.Expect(tablet.GetByTestId("child-row")).ToHaveCountAsync(2);
        await Assertions.Expect(tablet.GetByTestId("outings-button")).ToHaveCountAsync(0);

        var office = await SignedInAsync(place.DirectorEmail);
        await office.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Outings", Exact = true }).ClickAsync();
        await office.WaitForURLAsync(WebUrl("/app/outings"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("outings-rule")).ToContainTextAsync("Ontario's regulation asks for no consent to an outing");
        await Assertions.Expect(office.GetByTestId("outings-coming")).ToContainTextAsync("No outing is planned.");
        // What is missing is said, and what was typed stays.
        await office.GetByLabel("Where", Exactly).FillAsync("Science centre");
        await office.GetByRole(AriaRole.Button, new() { Name = "Ask the families" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("outing-problem")).ToHaveTextAsync("Say what they do there.");
        await Assertions.Expect(office.GetByLabel("Where", Exactly)).ToHaveValueAsync("Science centre");
        await office.GetByLabel("Day", Exactly).FillAsync(Iso(day));
        await office.GetByLabel("They leave at").FillAsync("09:30");
        await office.GetByLabel("They are back at").FillAsync("14:00");
        await office.GetByLabel("What they do there").FillAsync("See the dinosaurs");
        await office.GetByLabel("How they get there").FillAsync("By school bus, half an hour");
        await office.GetByLabel("Who watches them").FillAsync("2 staff and a parent");
        await office.GetByLabel("How parents reach staff while they are out").FillAsync("416-555-0140");
        await office.GetByLabel("Busy Bees (2 children)").CheckAsync();
        await office.GetByRole(AriaRole.Button, new() { Name = "Ask the families" }).ClickAsync();
        // Theo's family has no address on file, so one email went.
        await Assertions.Expect(office.GetByTestId("outings-status")).ToHaveTextAsync($"Science centre, {Long(day)}: Asked 2 children's families, with 1 email.");
        await Assertions.Expect(office.GetByTestId("outing-row").GetByTestId("outing-counts")).ToHaveTextAsync("0 may go, 2 still to answer");
        await Assertions.Expect(office.GetByLabel("Where", Exactly)).ToHaveValueAsync("");

        // The parent finds it under their child, reads all of it, and says yes.
        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(phone.GetByTestId("family-outings-link")).ToHaveTextAsync("1 outing to answer");
        await FitsAsync(phone);
        await phone.GotoAsync(WebUrl($"/app/family/{place.Iris}"));
        await Assertions.Expect(phone.GetByTestId("family-outings-awaited")).ToContainTextAsync("Please say whether Iris may go");
        await FitsAsync(phone);
        await phone.GetByTestId("family-outings-awaited").GetByRole(AriaRole.Link).ClickAsync();
        await phone.WaitForURLAsync(WebUrl($"/app/family/{place.Iris}/outings"));
        var outing = phone.GetByTestId("family-outing");
        await Assertions.Expect(outing.Locator("h2")).ToHaveTextAsync($"Science centre, {Long(day)}");
        await Assertions.Expect(outing.GetByTestId("family-outing-state")).ToHaveTextAsync("Please answer before they leave. Without a yes, Iris stays at the centre.");
        await Assertions.Expect(outing.Locator("dd")).ToHaveTextAsync(
            ["Science centre", $"{Long(day)}, {day.Year}, 9:30 AM to 2:00 PM", "See the dinosaurs", "By school bus, half an hour", "2 staff and a parent", "416-555-0140"]);
        await FitsAsync(phone);
        await outing.GetByLabel("Yes, Iris may go").CheckAsync();
        await outing.GetByLabel("Type your full name to sign").FillAsync("Petra Novak");
        await outing.GetByRole(AriaRole.Button, new() { Name = "Sign", Exact = true }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("outing-answered")).ToHaveTextAsync("Thank you. The staff at OutingPlanned Main see it now: Iris may go.");
        await Assertions.Expect(phone.GetByTestId("family-outing-state")).ToHaveTextAsync("Iris may go.");
        await Assertions.Expect(phone.GetByTestId("family-outing-signed")).ToHaveTextAsync($"Petra Novak (Mother), in the app on {Full(today)}");
        await FitsAsync(phone);

        // The tablet has it by itself, a week before the day.
        await Assertions.Expect(tablet.GetByTestId("outings-button")).ToHaveTextAsync("Outings");
        await tablet.GetByTestId("outings-button").ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("outing-title")).ToHaveTextAsync($"Science centre, {Long(day)}");
        await Assertions.Expect(tablet.GetByTestId("outing-goes").Locator("li")).ToHaveTextAsync(["Iris Novak"]);
        await Assertions.Expect(tablet.GetByTestId("outing-stays").Locator("li")).ToHaveTextAsync(["Theo Brandt: no answer yet"]);

        // She changes her mind: the list that is open on the tablet follows, and the office has both answers.
        await phone.GetByText("Change your answer").ClickAsync();
        await phone.GetByLabel("No, Iris stays at the centre").CheckAsync();
        await phone.GetByLabel("Type your full name to sign").FillAsync("Petra Novak");
        await phone.GetByRole(AriaRole.Button, new() { Name = "Sign", Exact = true }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("family-outing-state")).ToHaveTextAsync("Iris stays at the centre.");
        await Assertions.Expect(tablet.GetByTestId("outing-stays").Locator("li")).ToHaveTextAsync(["Iris Novak: the family said no", "Theo Brandt: no answer yet"]);
        await Assertions.Expect(tablet.GetByTestId("outing-goes").Locator("li")).ToHaveCountAsync(0);
        await office.GetByTestId("outing-link").ClickAsync();
        await office.WaitForURLAsync(new Regex("/app/outings/[0-9a-f-]{36}$"));
        await Assertions.Expect(office.GetByTestId("outing-counts")).ToHaveTextAsync("0 may go, 1 stays at the centre, 1 still to answer");
        var iris = office.GetByTestId("outing-child").Filter(new() { HasText = "Iris Novak" });
        await Assertions.Expect(iris.GetByTestId("outing-child-standing")).ToHaveTextAsync("Stays at the centre");
        await iris.GetByText("Earlier answers").ClickAsync();
        await Assertions.Expect(iris.Locator("details li")).ToHaveTextAsync([$"May go: Petra Novak (Mother), in the app on {Full(today)}"]);

        // Another family's child is nobody they can answer for, and planning isn't theirs.
        await phone.GotoAsync(WebUrl($"/app/family/{place.Theo}/outings"));
        await Assertions.Expect(phone.GetByTestId("outings-not-found")).ToHaveTextAsync("There's no child here that you can see.");
        await phone.GotoAsync(WebUrl("/app/outings"));
        await phone.WaitForURLAsync(new Regex("/app/not-allowed"));
    }

    [Fact]
    public async Task ADirector_RemindsAFamily_TypesInAFormSignedOnPaper_AndPrintsTheLists()
    {
        var place = await SavedPlaceAsync("OutingPaper");
        var today = await TodayAsync();
        var outingId = await SavedOutingAsync(place, OutingKind.Regular);
        var office = await SignedInAsync(place.DirectorEmail);
        await office.GotoAsync(WebUrl($"/app/outings/{outingId}"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("outing-title")).ToHaveTextAsync("Playground");
        await Assertions.Expect(office.GetByTestId("outing-room-names")).ToHaveTextAsync("OutingPaper Main: Busy Bees");
        var theo = office.GetByTestId("outing-child").Filter(new() { HasText = "Theo Brandt" });
        await Assertions.Expect(theo.GetByTestId("outing-child-no-email")).ToHaveTextAsync("No parent with an email address, so ask on paper.");

        // Once a day is enough.
        await office.GetByTestId("outing-remind").ClickAsync();
        await Assertions.Expect(office.GetByTestId("outing-status")).ToHaveTextAsync("Reminded 2 children's families, with 1 email.");
        await Assertions.Expect(office.GetByTestId("outing-reminded")).ToContainTextAsync($"Last reminded on {Full(today)} at ");
        await office.GetByTestId("outing-remind").ClickAsync();
        await Assertions.Expect(office.GetByTestId("outing-warning")).ToHaveTextAsync("These families were already reminded today.");

        // Theo's father signs a form at the door.
        Assert.Equal(["Iris Novak", "Theo Brandt"], await NamesInAsync(office, "outing-forms-pdf", "outing-forms-"));
        var paper = office.GetByTestId("outing-paper");
        await paper.GetByRole(AriaRole.Button, new() { Name = "Save the answer" }).ClickAsync();
        await Assertions.Expect(paper.GetByTestId("outing-paper-problem")).ToHaveTextAsync("Choose the child.");
        await paper.GetByLabel("Child", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Theo Brandt (No answer yet)" });
        await paper.GetByLabel("May go", new() { Exact = true }).CheckAsync();
        await paper.GetByLabel("Parent who signed it").FillAsync("Bob Brandt");
        await paper.GetByLabel("Day it was signed").FillAsync(Iso(today.AddDays(-1)));
        await paper.GetByRole(AriaRole.Button, new() { Name = "Save the answer" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("outing-status")).ToHaveTextAsync("Saved for Theo Brandt.");
        await Assertions.Expect(theo.GetByTestId("outing-child-standing")).ToHaveTextAsync("May go");
        await Assertions.Expect(theo.GetByTestId("outing-child-signed")).ToHaveTextAsync($"Bob Brandt, on paper on {Full(today.AddDays(-1))} (typed in by Test OutingPaper-director)");
        await Assertions.Expect(office.GetByTestId("outing-counts")).ToHaveTextAsync("1 may go, 1 still to answer");
        // The day stays for the next form of the pile; the rest is empty again.
        await Assertions.Expect(paper.GetByLabel("Parent who signed it")).ToHaveValueAsync("");
        await Assertions.Expect(paper.GetByLabel("Day it was signed")).ToHaveValueAsync(Iso(today.AddDays(-1)));

        // On paper: one form for the family still to answer, and the list with both.
        await Assertions.Expect(office.GetByTestId("outing-forms-pdf")).ToHaveTextAsync("Download the form to sign on paper, for the family still to answer (PDF)");
        Assert.Equal(["Iris Novak"], await NamesInAsync(office, "outing-forms-pdf", "outing-forms-"));
        Assert.Equal(["Iris Novak", "Theo Brandt"], await NamesInAsync(office, "outing-list-pdf", "outing-consents-"));

        // It ends without a word to the families, and is found under those that are over.
        await office.GetByTestId("outing-end").ClickAsync();
        await office.GetByRole(AriaRole.Button, new() { Name = "Keep" }).ClickAsync();
        await office.GetByTestId("outing-end").ClickAsync();
        await office.GetByTestId("outing-end-confirm").ClickAsync();
        await Assertions.Expect(office.GetByTestId("outing-status")).ToHaveTextAsync("It has ended. Nobody was told.");
        await Assertions.Expect(office.GetByTestId("outing-ended")).ToContainTextAsync("Ended by Test OutingPaper-director on ");
        await Assertions.Expect(office.GetByTestId("outing-child")).ToHaveCountAsync(1);
        await Assertions.Expect(office.GetByTestId("outing-paper")).ToHaveCountAsync(0);
        await office.GetByRole(AriaRole.Link, new() { Name = "← Outings" }).ClickAsync();
        await office.GetByTestId("outings-past").GetByText("1 outing", new() { Exact = true }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("outings-past").GetByTestId("outing-counts")).ToHaveTextAsync("1 may go");
    }

    [Fact]
    public async Task WhenAnOutingChanges_AParentsPageOpenedBefore_SaysSo_AndAsksAgain()
    {
        var place = await SavedPlaceAsync("OutingChanged");
        var day = (await TodayAsync()).AddDays(5);
        var outingId = await SavedOutingAsync(place, OutingKind.OneDay, day);
        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl($"/app/family/{place.Iris}/outings"));
        await phone.GetByLabel("Yes, Iris may go").CheckAsync();
        await phone.GetByLabel("Type your full name to sign").FillAsync("Petra Novak");

        // They leave an hour later, which isn't what the parent is about to sign.
        var office = await SignedInAsync(place.DirectorEmail);
        await office.GotoAsync(WebUrl($"/app/outings/{outingId}"));
        await IsReadyAsync(office);
        await office.GetByTestId("outing-change").ClickAsync();
        await Assertions.Expect(office.GetByLabel("Busy Bees (2 children)")).ToBeCheckedAsync();
        await office.GetByLabel("They leave at").FillAsync("10:30");
        await office.GetByRole(AriaRole.Button, new() { Name = "Save the change" }).ClickAsync();
        await office.WaitForURLAsync(url => Regex.IsMatch(url, "/app/outings/[0-9a-f-]{36}$") && !url.EndsWith(outingId.ToString(), StringComparison.Ordinal));
        await Assertions.Expect(office.GetByTestId("outing-status")).ToHaveTextAsync("Asked 2 children's families, with 1 email.");
        await Assertions.Expect(office.GetByTestId("outing-told")).ToContainTextAsync("10:30 AM to 2:00 PM");

        await phone.GetByRole(AriaRole.Button, new() { Name = "Sign", Exact = true }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("outing-problem")).ToHaveTextAsync("The centre changed or called off this outing. Here is what is planned now.");
        var outing = phone.GetByTestId("family-outing");
        await Assertions.Expect(outing).ToHaveCountAsync(1);
        await Assertions.Expect(outing).ToContainTextAsync("10:30 AM to 2:00 PM");
        await Assertions.Expect(outing.GetByTestId("family-outing-state")).ToContainTextAsync("Please answer before they leave.");
        await Assertions.Expect(outing.GetByLabel("Yes, Iris may go")).Not.ToBeCheckedAsync();
        await FitsAsync(phone);

        // The first one says what became of it, and leads to the one that counts.
        await office.GotoAsync(WebUrl($"/app/outings/{outingId}"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("outing-ended")).ToContainTextAsync("so these answers no longer count.");
        await office.GetByTestId("outing-next").ClickAsync();
        await Assertions.Expect(office.GetByTestId("outing-told")).ToContainTextAsync("10:30 AM to 2:00 PM");
        await Assertions.Expect(office.GetByTestId("outing-ended")).ToHaveCountAsync(0);

        // Called off while the parent's page is open: their yes says why it doesn't count.
        await office.GetByTestId("outing-end").ClickAsync();
        await office.GetByTestId("outing-end-confirm").ClickAsync();
        await Assertions.Expect(office.GetByTestId("outing-status")).ToHaveTextAsync("Told 2 children's families, with 1 email.");
        await phone.GetByLabel("Yes, Iris may go").CheckAsync();
        await phone.GetByLabel("Type your full name to sign").FillAsync("Petra Novak");
        await phone.GetByRole(AriaRole.Button, new() { Name = "Sign", Exact = true }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("outing-problem")).ToHaveTextAsync("The centre changed or called off this outing. Here is what is planned now.");
        await Assertions.Expect(phone.GetByTestId("no-outings")).ToHaveTextAsync("OutingChanged Main has no outing planned.");
    }

    [Fact]
    public async Task InFrench_TheParentAndTheDirector_ReadAndActInFrench()
    {
        var place = await SavedPlaceAsync("OutingFrench");
        var day = (await TodayAsync()).AddDays(5);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            await db.Users.Where(u => u.Email == place.ParentEmail || u.Email == place.DirectorEmail).ExecuteUpdateAsync(users => users.SetProperty(u => u.Language, "fr"));
        }
        await SavedOutingAsync(place, OutingKind.OneDay, day);
        await SavedOutingAsync(place, OutingKind.Regular);

        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(phone.GetByTestId("family-outings-link")).ToHaveTextAsync("2 sorties attendent votre réponse");
        await phone.GetByTestId("family-outings-link").ClickAsync();
        await Assertions.Expect(phone.Locator("h1")).ToHaveTextAsync("Sorties pour Iris");
        var library = phone.GetByTestId("family-outing").First;
        await Assertions.Expect(library.GetByTestId("family-outing-state")).ToHaveTextAsync("Veuillez répondre avant le départ. Sans un oui, Iris reste au centre.");
        await Assertions.Expect(library.Locator("dt")).ToHaveTextAsync(["Où", "Quand", "Activité", "Transport", "Surveillance", "Comment joindre le personnel"]);
        await FitsAsync(phone);
        await library.GetByLabel("Oui, Iris peut y aller").CheckAsync();
        await library.GetByLabel("Entrez votre nom complet pour signer").FillAsync("Petra Novak");
        await library.GetByRole(AriaRole.Button, new() { Name = "Signer", Exact = true }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("outing-answered")).ToHaveTextAsync("Merci. Le personnel du centre OutingFrench Main le voit maintenant : Iris peut y aller.");
        await FitsAsync(phone);

        var office = await SignedInAsync(place.DirectorEmail, Phone());
        await office.GotoAsync(WebUrl("/app/outings"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.Locator("h1")).ToHaveTextAsync("Sorties");
        await Assertions.Expect(office.GetByTestId("outings-coming").GetByTestId("outing-counts")).ToHaveTextAsync("1 peut y aller, 1 sans réponse");
        await FitsAsync(office);
        await office.GetByLabel("Où", Exactly).FillAsync("Musée");
        await office.GetByRole(AriaRole.Button, new() { Name = "Consulter les familles" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("outing-problem")).ToHaveTextAsync("Indiquez ce que les enfants y font.");
        await office.GetByTestId("outings-coming").GetByTestId("outing-link").ClickAsync();
        await Assertions.Expect(office.GetByTestId("outing-child-standing")).ToHaveTextAsync(["Peut y aller", "Pas encore de réponse"]);
        await FitsAsync(office);
        await office.GetByTestId("outing-change").ClickAsync();
        await Assertions.Expect(office.GetByTestId("outing-form")).ToBeVisibleAsync();
        await FitsAsync(office);
    }

    private sealed record Place(TestOrganisation Organisation, Guid Room, Guid Iris, Guid Theo, string ParentEmail, string DirectorEmail);

    /// <summary>A centre with one toddler room, an educator, Iris, whose mother signs in and gets emails, and Theo, whose family isn't on file.</summary>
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
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Petra Novak", Email = parentEmail, CreatedAtUtc = made,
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
        return new Place(organisation, room.Id, iris.Id, theo.Id, parentEmail, directorEmail);
    }

    /// <summary>An outing of the room, planned an hour ago: to the library on a day, or to a playground regularly.</summary>
    private async Task<Guid> SavedOutingAsync(Place place, OutingKind kind, DateOnly? day = null)
    {
        var once = kind == OutingKind.OneDay;
        var outing = new Outing
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Organisation.CentreId, Kind = kind,
            Place = once ? "Public library" : "Playground", Activity = once ? "Story time" : "Free play",
            Day = day, LeavesAt = once ? new TimeOnly(9, 30) : null, BackAt = once ? new TimeOnly(14, 0) : null, HowOften = once ? null : "Most mornings, for an hour",
            Transportation = "On foot, 10 minutes", Supervision = "2 staff", Contact = "416-555-0140",
            CreatedAtUtc = DateTimeOffset.UtcNow.AddHours(-1), CreatedByName = "Dana Director",
        };
        outing.Rooms.Add(new OutingRoom { Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Organisation.CentreId, OutingId = outing.Id, RoomId = place.Room });
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Add(outing);
        await db.SaveChangesAsync();
        return outing.Id;
    }

    /// <summary>Which of the two children a downloaded PDF names.</summary>
    private static async Task<IEnumerable<string>> NamesInAsync(IPage page, string link, string fileName)
    {
        var download = await page.RunAndWaitForDownloadAsync(() => page.GetByTestId(link).ClickAsync());
        Assert.StartsWith(fileName, download.SuggestedFilename, StringComparison.Ordinal);
        using var document = PdfDocument.Open(await File.ReadAllBytesAsync((await download.PathAsync())!));
        var text = string.Join(" ", document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
        return new[] { "Iris Novak", "Theo Brandt" }.Where(name => text.Contains(name, StringComparison.Ordinal));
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

    private static string Full(DateOnly day) => day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    private static PageGetByLabelOptions Exactly => new() { Exact = true };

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
        await IsReadyAsync(page);
        await page.GetByTestId("room-tab").Filter(new() { HasText = "Busy Bees" }).ClickAsync();
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
