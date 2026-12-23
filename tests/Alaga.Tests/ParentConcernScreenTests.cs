using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// The log of parents' concerns (gaps in the plan, task 11), in a real browser: a parent raises one on their
/// phone, the director answers it, and one that was said at the door is written down. Who may see what, and
/// when an answer is late, are database and unit tests.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ParentConcernScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string Coat = "Iris came home without her coat on Monday, and it was minus 15.";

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
    public async Task AParentRaisesAConcernOnTheirPhone_TheDirectorAnswers_AndTheParentWritesBack()
    {
        var place = await SavedPlaceAsync("ConcernRaised");
        var today = await TodayAsync();
        var due = Day(ParentConcernRules.AnswerDue(today, 2, CentreCalendar.Empty), today);

        // The parent finds the page, and sends what they wrote about their child.
        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(phone.GetByTestId("family-concerns-link").Locator("..")).ToHaveTextAsync("Your concerns: tell the centre when something isn't right.");
        await phone.GetByTestId("family-concerns-link").ClickAsync();
        await phone.WaitForURLAsync(WebUrl("/app/family/concerns"));
        await Assertions.Expect(phone.GetByTestId("family-concern-days")).ToHaveTextAsync("ConcernRaised Main gives you a first answer within 2 business days.");
        await Assertions.Expect(phone.GetByTestId("family-concern-at-risk")).ToContainTextAsync("call the children's aid society where the child lives, or 911");
        await Assertions.Expect(phone.Locator("#concern-about option")).ToHaveTextAsync(["Iris Novak", "The centre in general"]);
        await FitsAsync(phone);
        // Spaces alone are nothing to send, and the choices made stay.
        await phone.Locator("#concern-about").SelectOptionAsync(new SelectOptionValue { Label = "The centre in general" });
        await phone.Locator("#concern-text").FillAsync("   ");
        await SendAsync(phone, "family-concern-form");
        await Assertions.Expect(phone.GetByTestId("concern-problem")).ToHaveTextAsync("Write what you want the centre to know.");
        await Assertions.Expect(phone.Locator("#concern-about option:checked")).ToHaveTextAsync("The centre in general");
        await phone.Locator("#concern-about").SelectOptionAsync(new SelectOptionValue { Label = "Iris Novak" });
        await phone.Locator("#concern-text").FillAsync(Coat);
        await SendAsync(phone, "family-concern-form");
        await Assertions.Expect(phone.GetByTestId("concern-done")).ToHaveTextAsync("Thank you. The centre has it, and the answer will be on this page.");
        await Assertions.Expect(phone.GetByTestId("family-concern")).ToHaveCountAsync(1);
        await Assertions.Expect(phone.GetByTestId("family-concern-text")).ToHaveTextAsync(Coat);
        await Assertions.Expect(phone.GetByTestId("family-concern-standing")).ToHaveTextAsync($"The centre gives you a first answer by {due}.");
        await Assertions.Expect(phone.Locator("#concern-text")).ToHaveValueAsync("");
        await Assertions.Expect(phone.GetByTestId("family-concern").Locator("summary")).ToHaveTextAsync("Add something");
        await FitsAsync(phone);

        // It is the first thing on the director's first page.
        var office = await SignedInAsync(place.DirectorEmail);
        await Assertions.Expect(office.GetByTestId("home-concern")).ToHaveTextAsync(new Regex($@"^\s*Petra Novak\s+\(ConcernRaised Main\):\s+No answer yet\. The first one is due by {due}\.\s*$"));
        await office.GetByTestId("home-concern").GetByRole(AriaRole.Link).ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-title")).ToHaveTextAsync("Concern from Petra Novak");
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("concern-text")).ToHaveTextAsync(Coat);
        await Assertions.Expect(office.GetByTestId("concern-nothing-yet")).ToHaveTextAsync("Nothing yet.");
        await Assertions.Expect(office.GetByTestId("concern-close-later")).ToHaveTextAsync("You can close it once the parent has an answer.");
        await Assertions.Expect(office.GetByTestId("concern-take-back")).ToHaveCountAsync(0);

        // What was done is for the office. The answer is for the parent.
        await office.Locator("#step-text").FillAsync("Asked Grace. The coat was in the cubby.");
        await office.GetByTestId("concern-step-save").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-status")).ToHaveTextAsync("It's written down.");
        await office.GetByTestId("concern-answer-save").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-answer-problem")).ToHaveTextAsync("Write your answer.");
        await office.GetByLabel("Your answer").FillAsync("It was in the cubby. We check each hook at pickup now.");
        await office.GetByTestId("concern-answer-save").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-status")).ToHaveTextAsync("Your answer is on their page.");
        await Assertions.Expect(office.GetByTestId("concern-warning")).ToHaveCountAsync(0);
        await Assertions.Expect(office.GetByTestId("concern-standing")).ToHaveTextAsync($"Answered on {Day(today, today)}, and still open.");
        await Assertions.Expect(office.GetByTestId("concern-entry").Locator("strong")).ToHaveTextAsync(["What was done", "Answer, on their page"]);
        await Assertions.Expect(office.Locator("#answer-text")).ToHaveValueAsync("");
        await office.GotoAsync(WebUrl("/app"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("home-concerns")).ToHaveCountAsync(0);

        // The parent's first page says so. They read the answer, not the step, and write back.
        await phone.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(phone.GetByTestId("family-concerns-link").Locator("..")).ToHaveTextAsync("Your concerns: there is an answer for you.");
        await phone.GetByTestId("family-concerns-link").ClickAsync();
        await Assertions.Expect(phone.GetByTestId("family-concern-line")).ToHaveTextAsync(new Regex(@"^\s*It was in the cubby\. We check each hook at pickup now\.\s+Test ConcernRaised-director, \w+ \d+, \d{4}\s*$"));
        await Assertions.Expect(phone.Locator("main")).Not.ToContainTextAsync("Asked Grace");
        await phone.GetByText("Write back").ClickAsync();
        await FitsAsync(phone);
        var back = phone.GetByTestId("family-concern-write-back");
        await back.GetByLabel("What you want the centre to know").FillAsync(" ");
        await SendAsync(phone, "family-concern-write-back");
        await Assertions.Expect(phone.GetByTestId("family-concern-problem")).ToHaveTextAsync("Write what you want the centre to know.");
        await Assertions.Expect(phone.GetByTestId("concern-problem")).ToHaveCountAsync(0);
        await back.GetByLabel("What you want the centre to know").FillAsync("It happened again today.");
        await SendAsync(phone, "family-concern-write-back");
        await Assertions.Expect(phone.GetByTestId("concern-done")).ToHaveTextAsync("Thank you. The centre has what you wrote.");
        await Assertions.Expect(phone.GetByTestId("family-concern-line")).ToHaveCountAsync(2);
        await Assertions.Expect(phone.GetByTestId("family-concern-line").Last).ToContainTextAsync("You wrote this on ");
        await FitsAsync(phone);

        // The director calls, writes that down, and closes it.
        await office.GotoAsync(WebUrl("/app/concerns"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("concern-row-standing")).ToHaveTextAsync($"The parent wrote back on {Day(today, today)}.");
        await office.GetByTestId("concern-link").ClickAsync();
        await office.GetByTestId("concern-answer").GetByLabel("By phone").CheckAsync();
        await office.GetByLabel("What you told them").FillAsync("Called her. We bought spare coats.");
        await office.GetByTestId("concern-answer-save").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-status")).ToHaveTextAsync("The answer is written down.");
        await office.Locator("#close-note").FillAsync("Settled by phone.");
        await office.GetByTestId("concern-close-save").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-status")).ToHaveTextAsync("The concern is closed.");
        await Assertions.Expect(office.GetByTestId("concern-standing")).ToHaveTextAsync($"Closed on {Day(today, today)}.");
        await Assertions.Expect(office.GetByTestId("concern-answer")).ToHaveCountAsync(0);
        await office.GetByTestId("concern-reopen").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-status")).ToHaveTextAsync("The concern is open again.");
        await office.GetByTestId("concern-close-save").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-status")).ToHaveTextAsync("The concern is closed.");
        await office.GetByRole(AriaRole.Link, new() { Name = "← Parents' concerns" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("concerns-none")).ToHaveTextAsync("No concern is open.");
        await office.GetByTestId("concerns-done").GetByText("1 concern").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-row-standing")).ToHaveTextAsync($"Closed on {Day(today, today)}.");

        await phone.ReloadAsync();
        await Assertions.Expect(phone.GetByTestId("family-concern-line").Last).ToContainTextAsync("The centre spoke with you about this by phone.");
        await Assertions.Expect(phone.Locator("main")).Not.ToContainTextAsync("spare coats");
        await Assertions.Expect(phone.GetByTestId("family-concern-standing")).ToHaveTextAsync(
            $"The centre closed this on {Day(today, today)}. If it isn't settled for you, write back and it opens again.");
    }

    [Fact]
    public async Task ADirectorWritesDownWhatAParentSaid_AndTheOwnerKeepsOneToThemselves()
    {
        var place = await SavedPlaceAsync("ConcernSpoken");
        var today = await TodayAsync();
        var office = await SignedInAsync(place.DirectorEmail);
        await office.GetByRole(AriaRole.Link, new() { Name = "Concerns", Exact = true }).ClickAsync();
        await office.WaitForURLAsync(WebUrl("/app/concerns"));
        await Assertions.Expect(office.GetByTestId("concerns-none")).ToBeVisibleAsync();
        await Assertions.Expect(office.GetByTestId("concerns-rule")).ToContainTextAsync("O. Reg. 137/15, s. 45 and 45.1");
        await Assertions.Expect(office.GetByTestId("concern-owner-only-tick")).ToHaveCountAsync(0);

        // What is missing is said, and what was typed stays. Choosing the parent fills in their one child.
        await office.Locator("#concern-said").FillAsync("The gate sticks.");
        await office.GetByTestId("concern-form-save").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-form-problem")).ToHaveTextAsync("Say who raised it.");
        await Assertions.Expect(office.Locator("#concern-said")).ToHaveValueAsync("The gate sticks.");
        await office.Locator("#concern-who").SelectOptionAsync(new SelectOptionValue { Label = "Petra Novak (Iris)" });
        await Assertions.Expect(office.Locator("#concern-child option:checked")).ToHaveTextAsync("Iris Novak");
        await office.Locator("#concern-child").SelectOptionAsync(new SelectOptionValue { Label = "The centre in general" });
        await office.GetByLabel("By phone").CheckAsync();
        await office.Locator("#concern-day").FillAsync($"{today.AddDays(1):yyyy-MM-dd}");
        await office.GetByTestId("concern-form-save").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-form-problem")).ToHaveTextAsync("The day can't be after today.");
        await office.Locator("#concern-day").FillAsync($"{today.AddDays(-10):yyyy-MM-dd}");
        await office.Locator("#concern-at").FillAsync("08:15");
        await office.GetByTestId("concern-form-save").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concerns-status")).ToHaveTextAsync("It's written down.");
        var row = office.GetByTestId("concern-row");
        await Assertions.Expect(row).ToHaveCountAsync(1);
        await Assertions.Expect(row.GetByTestId("concern-link")).ToHaveTextAsync("Petra Novak");
        await Assertions.Expect(row).ToContainTextAsync("By phone.");
        await Assertions.Expect(row.GetByTestId("concern-row-standing")).ToHaveTextAsync(new Regex("^No answer yet\\. The first one was due by "));
        await Assertions.Expect(office.Locator("#concern-said")).ToHaveValueAsync("");

        // Late, it is on the Inspection page, until the answer is written down with the day it was given.
        await office.GotoAsync(WebUrl("/app/inspection"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("inspection-concern")).ToHaveTextAsync(new Regex(@"^\s*Petra Novak: No answer yet\. The first one was due by "));
        await office.GetByTestId("inspection-concern").GetByRole(AriaRole.Link).ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-facts")).ToContainTextAsync("The centre in general");
        await office.GetByTestId("concern-answer-save").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-answer-problem")).ToHaveTextAsync("Say how you answered.");
        var answer = office.GetByTestId("concern-answer");
        await Assertions.Expect(answer.GetByLabel("On their page")).ToHaveCountAsync(0);
        await answer.GetByLabel("In person").CheckAsync();
        await office.GetByLabel("What you told them").FillAsync("We oiled the hinge.");
        await office.Locator("#answer-day").FillAsync($"{today.AddDays(-9):yyyy-MM-dd}");
        await office.GetByTestId("concern-answer-save").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-status")).ToHaveTextAsync("The answer is written down.");
        await Assertions.Expect(office.GetByTestId("concern-entry")).ToContainTextAsync(", written down by Test ConcernSpoken-director on ");

        // The parent never raised it in the app, so it isn't on their page.
        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl("/app/family/concerns"));
        await Assertions.Expect(phone.GetByTestId("family-concern-form")).ToBeVisibleAsync();
        await Assertions.Expect(phone.GetByTestId("family-concern")).ToHaveCountAsync(0);

        // One written down by mistake is taken back, after a question.
        await office.GetByTestId("concern-take-back").ClickAsync();
        await office.GetByRole(AriaRole.Button, new() { Name = "Keep", Exact = true }).ClickAsync();
        await office.GetByTestId("concern-take-back").ClickAsync();
        await office.GetByTestId("concern-take-back-confirm").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-status")).ToHaveTextAsync("It's taken back.");
        await Assertions.Expect(office.GetByTestId("concern-take-back")).ToHaveCountAsync(0);

        // The centre's own days to a first answer.
        await office.GotoAsync(WebUrl("/app/concerns"));
        await IsReadyAsync(office);
        await office.GetByLabel("Business days").FillAsync("11");
        await office.GetByTestId("concerns-save-days").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concerns-days-problem")).ToHaveTextAsync("Choose from 1 to 10 business days.");
        await office.GetByLabel("Business days").FillAsync("1");
        await office.GetByTestId("concerns-save-days").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concerns-status")).ToHaveTextAsync("Saved.");
        await phone.ReloadAsync();
        await Assertions.Expect(phone.GetByTestId("family-concern-days")).ToHaveTextAsync("ConcernSpoken Main gives you a first answer within 1 business day.");

        // The parent keeps the next one to the owner. The owner finds it, and the director doesn't.
        await phone.Locator("#concern-text").FillAsync("The director shouted at Iris.");
        await phone.GetByLabel("Only the owner, because it is about someone who runs the centre").CheckAsync();
        await SendAsync(phone, "family-concern-form");
        await Assertions.Expect(phone.GetByTestId("family-concern-owner-only")).ToHaveTextAsync("Only the owner reads this one.");
        var owner = await SignedInAsync(place.Organisation.OwnerEmail);
        await Assertions.Expect(owner.GetByTestId("home-concern")).ToContainTextAsync("Petra Novak");
        await owner.GetByTestId("home-concern").GetByRole(AriaRole.Link).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("concern-owner-only")).ToHaveTextAsync("Only the owner. The centre's directors don't.");
        await office.GotoAsync(new Uri(owner.Url).ToString());
        await Assertions.Expect(office.GetByTestId("concern-not-found")).ToHaveTextAsync("That concern wasn't found.");
        await office.GotoAsync(WebUrl("/app"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("home-concerns")).ToHaveCountAsync(0);
        // The owner can write one down for themselves, too.
        await owner.GotoAsync(WebUrl("/app/concerns"));
        await IsReadyAsync(owner);
        await owner.Locator("#concern-who").SelectOptionAsync(new SelectOptionValue { Label = "Someone else" });
        await owner.GetByLabel("Their name").FillAsync("Nora Novak");
        await owner.Locator("#concern-said").FillAsync("The director came late.");
        await owner.GetByLabel("What you answered then").FillAsync("I said I would ask.");
        await owner.GetByTestId("concern-owner-only-tick").CheckAsync();
        await owner.GetByTestId("concern-form-save").ClickAsync();
        var open = owner.GetByTestId("concerns-open");
        await Assertions.Expect(open.GetByTestId("concern-link")).ToHaveTextAsync(["Petra Novak, about Iris Novak", "Nora Novak"]);
        await Assertions.Expect(open.GetByTestId("concern-row").Last).ToContainTextAsync("Only the owner sees it.");
        await office.GotoAsync(WebUrl("/app/concerns"));
        await Assertions.Expect(office.GetByTestId("concerns-none")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task InFrench_TheParentAndTheDirector_ReadAndActInFrench()
    {
        var place = await SavedPlaceAsync("ConcernFrench", withBrother: true);
        var today = await TodayAsync();
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            await db.Users.Where(u => u.Email == place.ParentEmail || u.Email == place.DirectorEmail).ExecuteUpdateAsync(users => users.SetProperty(u => u.Language, "fr"));
        }

        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl("/app/family/concerns"));
        await Assertions.Expect(phone.Locator("h1")).ToHaveTextAsync("Vos préoccupations");
        await Assertions.Expect(phone.GetByTestId("family-concern-days")).ToHaveTextAsync("ConcernFrench Main vous donne une première réponse dans un délai de 2 jours ouvrables.");
        // Of two children none is chosen for the parent.
        await Assertions.Expect(phone.Locator("#concern-about option")).ToHaveTextAsync(["Choisir…", "Iris Novak", "Milan Novak", "Le centre en général"]);
        await Assertions.Expect(phone.Locator("#concern-about")).ToHaveValueAsync("");
        await phone.Locator("#concern-about").SelectOptionAsync(new SelectOptionValue { Label = "Iris Novak" });
        await phone.Locator("#concern-text").FillAsync("Iris est rentrée sans son manteau.");
        await SendAsync(phone, "family-concern-form");
        await Assertions.Expect(phone.GetByTestId("concern-done")).ToHaveTextAsync("Merci. Le centre l'a reçue, et la réponse sera sur cette page.");
        await FitsAsync(phone);

        var office = await SignedInAsync(place.DirectorEmail, Phone());
        await Assertions.Expect(office.GetByTestId("home-concern")).ToContainTextAsync("Petra Novak");
        await office.GetByTestId("home-concern").GetByRole(AriaRole.Link).ClickAsync();
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("concern-title")).ToHaveTextAsync("Préoccupation de Petra Novak");
        await FitsAsync(office);
        await office.GetByLabel("Votre réponse").FillAsync("Il était dans son casier.");
        await office.GetByTestId("concern-answer-save").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-status")).ToHaveTextAsync("Votre réponse est sur la page du parent.");
        await Assertions.Expect(office.GetByTestId("concern-entry").Locator("strong")).ToHaveTextAsync("Réponse, sur sa page");
        await FitsAsync(office);
        await office.GotoAsync(WebUrl("/app/concerns"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.Locator("h1")).ToHaveTextAsync("Préoccupations des parents");
        await Assertions.Expect(office.GetByTestId("concern-link")).ToHaveTextAsync("Petra Novak, au sujet de Iris Novak");
        await office.GetByTestId("concern-form-save").ClickAsync();
        await Assertions.Expect(office.GetByTestId("concern-form-problem")).ToHaveTextAsync("Dites qui l'a soulevée.");
        await FitsAsync(office);

        await phone.ReloadAsync();
        await Assertions.Expect(phone.GetByTestId("family-concern-standing")).ToHaveTextAsync("Le centre vous a répondu.");
        await phone.GetByText("Répondre", new() { Exact = true }).ClickAsync();
        await FitsAsync(phone);
    }

    private sealed record Place(TestOrganisation Organisation, string ParentEmail, string DirectorEmail);

    /// <summary>A centre with Iris, whose mother signs in, and a director; Iris may have a brother there.</summary>
    private async Task<Place> SavedPlaceAsync(string name, bool withBrother = false)
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, name);
        var parentEmail = await TestAccounts.CreateAccountAsync(fixture, $"{name}-parent", Role.Parent, organisation.Id, organisation.CentreId);
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"{name}-director", Role.Director, organisation.Id, organisation.CentreId);
        var made = DateTimeOffset.UtcNow;
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var petra = new Contact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Petra Novak", Email = parentEmail, Phone = "416-555-0177", CreatedAtUtc = made,
            UserId = (await db.Users.SingleAsync(u => u.Email == parentEmail)).Id,
        };
        db.Add(petra);
        foreach (var first in withBrother ? ["Iris", "Milan"] : new[] { "Iris" })
        {
            var child = new Child
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FirstName = first, LastName = "Novak",
                DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-28)), CreatedAtUtc = made,
            };
            db.AddRange(child, new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = petra.Id, Relationship = "Mother",
                IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = made,
            });
        }
        await db.SaveChangesAsync();
        return new Place(organisation, parentEmail, directorEmail);
    }

    /// <summary>Presses the one button of a form on the parent's page, which loads the page again.</summary>
    private static Task SendAsync(IPage page, string form) => page.GetByTestId(form).GetByRole(AriaRole.Button).ClickAsync();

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

    private static string Day(DateOnly day, DateOnly today) => Languages.In(Languages.English, () => CalendarWords.DayOf(day, today));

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

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
