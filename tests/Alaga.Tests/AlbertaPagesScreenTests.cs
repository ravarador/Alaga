using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Billing;
using Alaga.Web.Enrollment;
using Alaga.Web.Localization;
using Alaga.Web.Planner;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 5: no page of a Calgary centre names Ontario's rules. An organisation whose only
/// centre is in Calgary has some of every kind of record. Its owner, a parent, a family on its waitlist
/// and its classroom tablet open every page there is, in English and in French, and every word on each,
/// seen or read out, is looked through for Ontario's law, ministry, forms and names. No page is wider than a
/// phone's screen, either: a table that is scrolls by itself. And no button or field has the browser's own look.
/// </summary>
/// <remarks>
/// The pages come from the app itself (<see cref="RouteAttribute"/>), so a page added later fails this
/// test until it is given a visit here, or a reason to leave it out.
/// </remarks>
[Collection(AspireAppCollection.Name)]
public class AlbertaPagesScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Alberta = TimeZoneInfo.FindSystemTimeZoneById("America/Edmonton");

    /// <summary>Words that belong to Ontario's rules, in English and French: ProvinceWordingTests' list.</summary>
    private static readonly string[] OntarioWords =
    [
        "Ontario", "O. Reg.", "Règl. de l'Ont.", "137/15", "Ministry", "ministry", "Ministère", "ministère", "Child Care Licensing System", "CCLS",
        "College", "l'Ordre", "RECE", "EPEI", "erious occurrence", "ncident grave", "ncidents graves", "rogram statement", "noncé de programme",
        "How does learning happen", "Comment apprend-on", "CWELCC", "children's aid", "aide à l'enfance",
    ];

    /// <summary>Pages that aren't a Calgary centre's, and why. No page may link to one of the first three.</summary>
    private static readonly Dictionary<string, string> LeftOut = new()
    {
        ["/app/safety/analysis/{CentreId:guid}/{Year:int}"] = "Ontario's yearly analysis: an Alberta centre has none.",
        ["/app/safety/occurrences/{OccurrenceId:guid}"] = "Ontario's serious occurrences: an Alberta centre has none.",
        ["/app/safety/hazards/{HazardId:guid}"] = "Ontario's notices of hazards: an Alberta centre has none.",
        ["/app/support"] = "For Alaga's own support staff, who help centres in every province.",
        ["/status"] = "The same for everyone, and it names the provinces whose clocks changed in 2026.",
    };

    /// <summary>
    /// Every word on the page: its title, its text, open or folded away, what a screen reader is told, and what is in
    /// its fields. Leaves out the choice of Ontario where an owner picks a province.
    /// </summary>
    private const string EveryWord = """
        () => {
          const texts = [document.title];
          const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
          while (walker.nextNode()) {
            if (!walker.currentNode.parentElement.closest('script, style, option[value="ON"]')) texts.push(walker.currentNode.data);
          }
          for (const name of ['aria-label', 'title', 'alt', 'placeholder'])
            for (const element of document.querySelectorAll(`[${name}]`)) texts.push(element.getAttribute(name));
          for (const field of document.querySelectorAll('input:not([type=hidden]), textarea')) texts.push(field.value);
          return texts.map(text => text.replace(/\s+/g, ' ').trim()).filter(text => text);
        }
        """;

    /// <summary>When the page is wider than the screen: what sticks out, and where its right edge is.</summary>
    private const string TooWide = """
        () => {
          const edge = element => Math.round(element.getBoundingClientRect().right);
          return document.documentElement.scrollWidth <= innerWidth ? [] : [...document.querySelectorAll('body *')]
            .filter(element => edge(element) > innerWidth && edge(element.parentElement) <= innerWidth && !element.closest('.scroll'))
            .map(element => `<${element.tagName.toLowerCase()} ${element.id || element.className || element.dataset.testid || ''}> at ${edge(element)}`);
        }
        """;

    /// <summary>
    /// The buttons and fields that look the way the browser draws them, as a copy that no style of the app reaches does:
    /// the page has no look for them, and neither does app.css.
    /// </summary>
    private const string BrowsersOwn = """
        () => {
          const outside = document.body.appendChild(document.createElement('div'));
          const root = outside.attachShadow({ mode: 'open' });
          const look = element => {
            const style = getComputedStyle(element);
            return element.tagName === 'BUTTON' ? style.backgroundColor : `${style.borderTopColor} ${style.borderTopLeftRadius}`;
          };
          const plain = element => {
            const copy = root.appendChild(element.cloneNode(false));
            const its = look(copy);
            copy.remove();
            return its;
          };
          const found = [...document.querySelectorAll('button, input:not([type=checkbox], [type=radio], [type=file], [type=hidden]), select, textarea')]
            .filter(element => look(element) === plain(element))
            .map(element => `<${element.tagName.toLowerCase()} ${element.id || element.name || element.dataset.testid || element.innerText}>`);
          outside.remove();
          return found;
        }
        """;

    private const string EveryLink = "() => [...document.querySelectorAll('a[href]')].map(link => new URL(link.href).pathname)";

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

    private enum Visitor
    {
        Anyone,
        Owner,
        Parent,
        Tablet,
    }

    /// <summary>A button to press on the page, by its name in English, and what then opens.</summary>
    private sealed record Press(string Opens, string Button, params object[] Names);

    /// <summary>One visit: the page's route, the address, words that show it opened with its record, and buttons that open more of it.</summary>
    private sealed record Visit(string Route, Visitor Who, string? Path = null, string? Shows = null, params Press[] Presses);

    private sealed record Calgary(
        TestOrganisation Organisation, Guid ChildId, Guid SchoolChildId, Guid StaffId, Guid RoomId, Guid IncidentId, Guid RollCallId, Guid AllegationId, Guid PayerId, string SignUpToken, string WaitlistToken, string OfferToken,
        IReadOnlyDictionary<string, string> Owners, IReadOnlyDictionary<string, string> Parents, IReadOnlyDictionary<string, Guid> Forms,
        IReadOnlyDictionary<string, Guid> Invoices, byte[] DoorKey, Guid OutingId, Guid ConcernId);

    private static List<Visit> VisitsTo(Calgary calgary, string language) =>
    [
        new("/signin", Visitor.Anyone),
        new("/forgot-password", Visitor.Anyone),
        new("/reset-password", Visitor.Anyone),
        new("/accept-invitation", Visitor.Anyone),
        new("/sign-up", Visitor.Anyone),
        new("/sign-up/{Token}", Visitor.Anyone, $"/sign-up/{calgary.SignUpToken}", "Prairie Child Care"),
        new("/inquire/{CentreId:guid}", Visitor.Anyone, $"/inquire/{calgary.Organisation.CentreId}", "Bow Valley"),
        new("/waitlist/{Token}", Visitor.Anyone, $"/waitlist/{calgary.WaitlistToken}", "Bow Valley"),
        new("/offer/{Token}", Visitor.Anyone, $"/offer/{calgary.OfferToken}", "Bow Valley"),
        new("/tablet", Visitor.Anyone),
        new("/not-found", Visitor.Anyone),
        new("/Error", Visitor.Anyone),

        new("/app", Visitor.Owner, Shows: "Bow Valley"),
        new("/app/not-allowed", Visitor.Owner),
        new("/app/account/passkeys", Visitor.Owner),
        new("/app/get-started", Visitor.Owner),
        new("/app/overview", Visitor.Owner, Shows: "Bow Valley"),
        new("/app/attendance", Visitor.Owner, Shows: "Homework club"),
        new("/app/organisation", Visitor.Owner, Shows: "Bow Valley", Presses: new Press("#hours-24", "Change hours for {0}", "Bow Valley")),
        new("/app/people", Visitor.Owner),
        new("/app/rooms", Visitor.Owner, Shows: "Homework club",
            Presses: [new("#room-sleep-checks", "Change {0}", "Cubs"), new("#room-rest-start", "Change {0}", "Bears")]),
        new("/app/children", Visitor.Owner, Shows: "Ava Lind"),
        new("/app/children/import", Visitor.Owner),
        new("/app/children/{ChildId:guid}", Visitor.Owner, $"/app/children/{calgary.ChildId}", "Ava Lind",
            new("#details-start", "Change details"), new("#contact-guardian", "Change {0}", "Kim Lind")),
        new("/app/children/{ChildId:guid}/plan", Visitor.Owner, $"/app/children/{calgary.ChildId}/plan", "Auto-injector", new Press("[data-testid=plan-form]", "Change the plan")),
        new("/app/observations", Visitor.Owner, Shows: "Ava"),
        new("/app/planner", Visitor.Owner, Shows: "Ramps and cars"),
        new("/app/calendar", Visitor.Owner, Shows: "Furnace repair",
            Presses: new Press("[data-testid=calendar-coming] [data-testid=calendar-form]", "Change {0}", Languages.In(language, () => CalendarWords.Line(Repair, Today)))),
        new("/app/outings", Visitor.Owner, Shows: "Public library"),
        new("/app/outings/{OutingId:guid}", Visitor.Owner, $"/app/outings/{calgary.OutingId}", "Ava Lind", new Press("[data-testid=outing-form]", "Change it")),
        new("/app/staff", Visitor.Owner, Shows: "Dana Fox", Presses: new Press("#staff-eighteen", "Change {0}", "Ann Low")),
        new("/app/staff/{StaffId:guid}", Visitor.Owner, $"/app/staff/{calgary.StaffId}", "Ben Low"),
        new("/app/staff/training", Visitor.Owner, Shows: "Staff meeting on helmets", Presses: new Press("[data-testid=training-policy-form]", "Change {0}", "Bikes and scooters")),
        new("/app/schedule", Visitor.Owner, Shows: "Ben Low"),
        new("/app/schedule/timesheets", Visitor.Owner, Shows: "Ben Low"),
        new("/app/safety", Visitor.Owner),
        new("/app/safety/roll-calls/{RollCallId:guid}", Visitor.Owner, $"/app/safety/roll-calls/{calgary.RollCallId}", "Ava Lind"),
        new("/app/safety/incidents/{IncidentId:guid}", Visitor.Owner, $"/app/safety/incidents/{calgary.AllegationId}", "grabbed their child's arm", new Press("[data-testid=incident-update-form]", "Add an update")),
        new("/app/inspection", Visitor.Owner, Shows: "Bears"),
        new("/app/tablets", Visitor.Owner, Shows: "Bow Valley"),
        new("/app/menus", Visitor.Owner, Shows: "Lentil soup"),
        new("/app/menus/allergies", Visitor.Owner, Shows: "Ava Lind"),
        new("/app/reports", Visitor.Owner, Shows: "Ava Lind"),
        new("/app/announcements", Visitor.Owner, Shows: "Skating on Friday"),
        new("/app/concerns", Visitor.Owner, Shows: "The gate sticks."),
        new("/app/concerns/{ConcernId:guid}", Visitor.Owner, $"/app/concerns/{calgary.ConcernId}", "It was in her cubby."),
        new("/app/enrollment", Visitor.Owner, Shows: "Theo Park",
            Presses: [new("[data-testid=offer-form]", "Offer a place…"), new("[id^=reason-]", "Take off the waitlist…")]),
        new("/app/documents", Visitor.Owner, Shows: "Family handbook"),
        new("/app/billing", Visitor.Owner),
        new("/app/billing/fees", Visitor.Owner, Shows: "Zoo trip", Presses: new Press("[data-testid=price-form]", "Change {0}", "Hot lunch")),
        new("/app/billing/invoices", Visitor.Owner, Shows: "Ava Lind", Presses: new Press("[data-testid=send-question]", "Send {0}'s invoice", "Camille Lind")),
        new("/app/billing/invoices/{InvoiceId:guid}", Visitor.Owner, $"/app/billing/invoices/{calgary.Invoices[Languages.English]}", "Zoo trip"),
        new("/app/billing/charges", Visitor.Owner, Shows: "Ava Lind"),
        new("/app/billing/payments", Visitor.Owner, Shows: "Kim Lind"),
        new("/app/billing/payments/{ContactId:guid}", Visitor.Owner, $"/app/billing/payments/{calgary.PayerId}", "Ava Lind"),
        new("/app/billing/children", Visitor.Owner, Shows: "Ava Lind"),
        new("/app/billing/children/{ChildId:guid}", Visitor.Owner, $"/app/billing/children/{calgary.ChildId}", "Second child"),
        new("/app/billing/children/{ChildId:guid}", Visitor.Owner, $"/app/billing/children/{calgary.SchoolChildId}", "CC-204"),
        // The month she was here yesterday, rather than the one to claim now, so there are days to read.
        new("/app/billing/claim", Visitor.Owner, $"/app/billing/claim?month={Today.AddDays(-1):yyyy-MM}", "Ava Lind",
            new("[data-testid=claim-days]", "Days for {0}", "Ava Lind"), new("[data-testid=claim-wage-form]", "Days and wage for {0}", "Ben Low")),
        new("/app/audit", Visitor.Owner),
        new("/app/demo-clock", Visitor.Owner),

        // First, because the code of the tablet at the door opens it for five minutes.
        new("/door/{Code}", Visitor.Parent, $"/door/{DoorCodes.At(calgary.DoorKey, DateTimeOffset.UtcNow)}", "Ava Lind"),
        new("/door", Visitor.Parent, Shows: "K7QM-4TZD"),
        new("/app/family", Visitor.Parent, Shows: "Ava Lind"),
        new("/app/family/calendar", Visitor.Parent, Shows: "Furnace repair"),
        new("/app/family/concerns", Visitor.Parent, Shows: "It was in her cubby."),
        new("/app/family/documents", Visitor.Parent, Shows: "Family handbook"),
        new("/app/family/email", Visitor.Parent),
        new("/app/family/menu", Visitor.Parent, Shows: "Lentil soup"),
        new("/app/family/invoices", Visitor.Parent, Shows: "Bow Valley"),
        new("/app/family/invoices/{InvoiceId:guid}", Visitor.Parent, $"/app/family/invoices/{calgary.Invoices[language]}", "Ava Lind"),
        new("/app/family/enrollment/{FormId:guid}", Visitor.Parent, $"/app/family/enrollment/{calgary.Forms[language]}", "Ava"),
        new("/app/family/{ChildId:guid}", Visitor.Parent, $"/app/family/{calgary.ChildId}", "Ava Lind"),
        new("/app/family/{ChildId:guid}/incidents/{IncidentId:guid}", Visitor.Parent, $"/app/family/{calgary.ChildId}/incidents/{calgary.IncidentId}", "sandbox"),
        new("/app/family/{ChildId:guid}/medications", Visitor.Parent, $"/app/family/{calgary.ChildId}/medications", "Amoxicillin"),
        new("/app/family/{ChildId:guid}/messages", Visitor.Parent, $"/app/family/{calgary.ChildId}/messages", "She slept well."),
        new("/app/family/{ChildId:guid}/outings", Visitor.Parent, $"/app/family/{calgary.ChildId}/outings", "Public library"),
        new("/app/family/{ChildId:guid}/plan", Visitor.Parent, $"/app/family/{calgary.ChildId}/plan", "Auto-injector"),
        new("/app/family/{ChildId:guid}/portfolio", Visitor.Parent, $"/app/family/{calgary.ChildId}/portfolio", "Built a ramp"),
        new("/app/family/{ChildId:guid}/reports/{Date}", Visitor.Parent, $"/app/family/{calgary.ChildId}/reports/{Today.AddDays(-1):yyyy-MM-dd}", "Lentil soup"),
        new("/app/family/{ChildId:guid}/tell", Visitor.Parent, $"/app/family/{calgary.ChildId}/tell?what=pickup", "Omar Haddad"),

        new("/tablet", Visitor.Tablet, Shows: "Ann Low"),
        new("/tablet/home", Visitor.Tablet, Shows: "Ava Lind", Presses:
        [
            new("[data-testid=emergency-panel]", "Emergency records"), new("[data-testid=outings-panel]", "Outings"), new("[data-testid=plan-panel]", "Plan for {0}", "Ava Lind"),
            new("[data-testid=report]", "Report for {0}", "Ava Lind"), new("[data-testid=incident-form]", "Log an incident for {0}", "Ava Lind"),
            new("[data-testid=medication-form]", "Medication for {0}", "Ava Lind"), new("[data-testid=check-out]", "Check out {0}", "Ava Lind"),
            new("[data-testid=follow-up]", "Find out about {0}", "Bea Lind"),
        ]),
        // Last, because it locks the tablet.
        new("/tablet/door", Visitor.Tablet, Shows: "/door"),
    ];

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Alberta).DateTime);

    /// <summary>A day the centre closes early, three weeks ahead, so that nothing else here is on it.</summary>
    private static CalendarEntry Repair => new(Guid.Empty, CalendarKind.ClosesEarly, Today.AddDays(21), Today.AddDays(21), "Furnace repair", EndsAt: new(13, 0));

    /// <summary>The routes of every page, with whether each turns interactive or is made on the server alone.</summary>
    private static Dictionary<string, bool> PagesOfTheApp() =>
        new[] { typeof(Alaga.Web.Components.App).Assembly, typeof(Alaga.Shared.Pages.StatusPage).Assembly }
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type.GetCustomAttributes<RouteAttribute>().Select(route => (
                route.Template, IsInteractive: type.GetCustomAttribute<ExcludeFromInteractiveRoutingAttribute>() is null)))
            .ToDictionary(page => page.Template, page => page.IsInteractive);

    [Fact]
    public async Task NoPageOfACalgaryCentre_NamesOntariosRules_OrIsWiderThanAPhone_InEnglishOrFrench()
    {
        var calgary = await AddCalgaryAsync();
        var pages = PagesOfTheApp();
        var problems = new ConcurrentBag<string>();
        foreach (var language in new[] { Languages.English, Languages.French })
        {
            var visits = VisitsTo(calgary, language);
            Assert.Empty(pages.Keys.Except(visits.Select(v => v.Route)).Except(LeftOut.Keys));
            Assert.Empty(visits.Select(v => v.Route).Concat(LeftOut.Keys).Except(pages.Keys));
            await Task.WhenAll(Enum.GetValues<Visitor>().Select(async who =>
            {
                var page = await SignedInAsync(calgary, who, language);
                foreach (var visit in visits.Where(v => v.Who == who))
                {
                    var name = $"{who}, {language}, {visit.Route}";
                    try
                    {
                        await OpenAsync(page, visit, language, pages[visit.Route]);
                        await ReadAsync(page, name);
                        foreach (var press in visit.Presses)
                        {
                            var button = Languages.In(language, () => Words.Of(press.Button, press.Names));
                            await page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).First.ClickAsync(new() { Timeout = 5000 });
                            await Assertions.Expect(page.Locator(press.Opens).First).ToBeVisibleAsync();
                            await ReadAsync(page, $"{name}, after \"{button}\"");
                        }
                        foreach (var link in (await page.EvaluateAsync<string[]>(EveryLink))
                            .Where(link => link.StartsWith("/app/safety/", StringComparison.Ordinal)
                                && !link.StartsWith("/app/safety/roll-calls/", StringComparison.Ordinal) && !link.StartsWith("/app/safety/emergency-records/", StringComparison.Ordinal)
                                && !link.StartsWith("/app/safety/incidents/", StringComparison.Ordinal)))
                        {
                            problems.Add($"{name}: links to {link}, which an Alberta centre doesn't have");
                        }
                    }
                    catch (Exception e) when (e is PlaywrightException or TimeoutException)
                    {
                        // Go on, so one run says everything that is wrong.
                        problems.Add($"{name}: {Shortened(e.Message)} The page says: {Shortened(await page.Locator("body").InnerTextAsync())}");
                    }
                }
                if (who is Visitor.Owner)
                {
                    // The room's and the staff training's records for an inspector, the emergency sheets, an outing's papers, and a child's plan. The families' enrollment forms are read by ProvinceWordingTests.
                    foreach (var (name, path, shows) in new[]
                    {
                        ("the room's records", $"/app/inspection/rooms/{calgary.RoomId}/pack.pdf?from={Today.AddDays(-7):yyyy-MM-dd}&to={Today:yyyy-MM-dd}", "Ava Lind"),
                        ("the staff training", $"/app/staff/training/{calgary.Organisation.CentreId}.pdf", "Bikes and scooters"),
                        ("the emergency sheets", $"/app/safety/emergency-records/{calgary.Organisation.CentreId}.pdf", "Ava Lind"),
                        ("the consents to an outing", $"/app/outings/{calgary.OutingId}/consents.pdf", "Ava Lind"),
                        ("the forms for an outing", $"/app/outings/{calgary.OutingId}/forms.pdf", "Ava Lind"),
                        ("the individualized plan", $"/app/children/{calgary.ChildId}/plan.pdf", "Ava Lind"),
                        ("the allergy list", $"/app/menus/allergies/{calgary.Organisation.CentreId}.pdf", "Ava Lind"),
                        ("the menu to put up", $"/app/menus/{calgary.Organisation.CentreId}/{Alaga.Web.Menus.MenuFile.MondayOf(Today):yyyy-MM-dd}.pdf", "Lentil soup"),
                        ("the invoice", $"/app/billing/invoices/{calgary.Invoices[Languages.English]}.pdf", "Ava Lind"),
                    })
                    {
                        var response = await page.Context.APIRequest.GetAsync(WebUrl(path));
                        Assert.True(response.Ok, $"{name}: {response.Status}");
                        using var document = PdfDocument.Open(await response.BodyAsync());
                        var text = string.Join(" ", document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
                        Assert.Contains(shows, text);
                        Look([text], $"{who}, {language}, {name}");
                    }
                }
                await page.Context.CloseAsync();
            }));
        }
        Assert.True(problems.IsEmpty, string.Join(Environment.NewLine, problems.Order()));

        async Task ReadAsync(IPage page, string name)
        {
            Look(await page.EvaluateAsync<string[]>(EveryWord), name);
            if (await page.EvaluateAsync<string[]>(BrowsersOwn) is { Length: > 0 } plain)
            {
                problems.Add($"{name}: has the browser's own {string.Join(", ", plain.Distinct())}");
            }
            var screen = page.ViewportSize!;
            await page.SetViewportSizeAsync(390, 844);
            if (await page.EvaluateAsync<string[]>(TooWide) is { Length: > 0 } wide)
            {
                problems.Add($"{name}: is wider than a phone's screen, by {string.Join(", ", wide)}");
            }
            await page.SetViewportSizeAsync(screen.Width, screen.Height);
        }

        void Look(IEnumerable<string> texts, string name)
        {
            foreach (var text in texts)
            {
                foreach (var word in OntarioWords.Where(word => text.Contains(word, StringComparison.Ordinal)))
                {
                    problems.Add($"{name}: \"{word}\" in \"{Shortened(text, word)}\"");
                }
            }
        }
    }

    private static string Shortened(string text, string word = "")
    {
        var from = Math.Max(0, text.IndexOf(word, StringComparison.Ordinal) - 80);
        return text.Substring(from, Math.Min(200, text.Length - from)).ReplaceLineEndings(" ");
    }

    /// <summary>Opens the page, in its language, and waits until it shows what it is about.</summary>
    private async Task OpenAsync(IPage page, Visit visit, string language, bool isInteractive)
    {
        await page.GotoAsync(WebUrl(visit.Path ?? visit.Route));
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", language);
        if (isInteractive && visit.Who is not Visitor.Anyone)
        {
            await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("main")).Not.ToContainTextAsync(new Regex("Loading|Chargement"));
        }
        if (visit.Shows is { } shows)
        {
            await page.WaitForFunctionAsync($"shows => ({EveryWord})().some(text => text.includes(shows))", shows, new() { Timeout = 5000 });
        }
    }

    /// <summary>A browser of their own for each visitor, in the language asked for.</summary>
    private async Task<IPage> SignedInAsync(Calgary calgary, Visitor who, string language)
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        if (language == Languages.French)
        {
            // Kept on this device, for the pages seen signed out.
            await page.GetByTestId("language-choice").ClickAsync();
            await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr");
        }
        if (who is Visitor.Anyone)
        {
            return page;
        }
        await page.Locator("input[type=email]").FillAsync((who is Visitor.Parent ? calgary.Parents : calgary.Owners)[language]);
        await page.Locator("input[type=password]").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = Languages.In(language, () => Words.Of("Sign in")), Exact = true }).ClickAsync();
        await page.WaitForURLAsync(url => new Uri(url).AbsolutePath.StartsWith("/app", StringComparison.Ordinal));
        if (who is Visitor.Tablet)
        {
            await page.GotoAsync(WebUrl("/app/tablets"));
            await page.Locator("#register-name").FillAsync($"Tablet {language}");
            await page.GetByRole(AriaRole.Button, new() { Name = Languages.In(language, () => Words.Of("Use this device as a tablet")) }).ClickAsync();
            await page.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true", StringComparison.Ordinal));
            await page.GetByLabel("Ann Low").CheckAsync();
            await page.Locator("#pin").FillAsync("2468");
            await page.GetByRole(AriaRole.Button, new() { Name = Languages.In(language, () => Words.Of("Unlock")), Exact = true }).ClickAsync();
            await page.WaitForURLAsync(url => url.EndsWith("/tablet/home", StringComparison.Ordinal));
        }
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();

    /// <summary>
    /// Bow Valley, in Calgary, with a room of each program and some of every kind of record a centre
    /// keeps, several of them late, missing or against a rule, so the pages have those things to say.
    /// </summary>
    private async Task<Calgary> AddCalgaryAsync()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Prairie");
        var owners = new Dictionary<string, string> { [Languages.English] = organisation.OwnerEmail };
        owners[Languages.French] = await TestAccounts.CreateAccountAsync(fixture, "prairie-owner-fr", Role.Owner, organisation.Id, null);
        var parents = new Dictionary<string, string>();
        foreach (var language in new[] { Languages.English, Languages.French })
        {
            parents[language] = await TestAccounts.CreateAccountAsync(fixture, $"prairie-parent-{language}", Role.Parent, organisation.Id, organisation.CentreId);
        }

        var now = DateTimeOffset.UtcNow;
        var today = Today;
        var yesterday = today.AddDays(-1);
        DateTimeOffset At(DateOnly day, int hour, int minute = 0) => new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(hour, minute)), Alberta), TimeSpan.Zero);
        // Today's attendance starts at midnight, so it has happened whatever time the test runs.
        var thisMorning = At(today, 0);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var organisationId = organisation.Id;
        var centreId = organisation.CentreId;
        await db.Users.Where(u => u.Email == owners[Languages.French] || u.Email == parents[Languages.French])
            .ExecuteUpdateAsync(users => users.SetProperty(u => u.Language, Languages.French));
        var centre = await db.Centres.SingleAsync(c => c.Id == centreId);
        centre.Name = "Bow Valley";
        centre.ParentsCheckIn = true;
        centre.Province = Provinces.Alberta;
        centre.TimeZoneId = Alberta.Id;
        centre.OpensAt = new TimeOnly(7, 0);
        centre.ClosesAt = new TimeOnly(18, 0);
        await db.SaveChangesAsync();

        T Add<T>(T row) where T : class
        {
            foreach (var (name, value) in new (string, object)[] { ("Id", Guid.NewGuid()), ("OrganisationId", organisationId), ("CentreId", centreId) })
            {
                if (typeof(T).GetProperty(name) is { } property && property.GetValue(row) is Guid id && id == Guid.Empty)
                {
                    property.SetValue(row, value);
                }
            }
            db.Add(row);
            return row;
        }

        Room AddRoom(string name, AgeGroup ageGroup) => Add(new Room { Name = name, AgeGroup = ageGroup, LicensedCapacity = 12, CreatedAtUtc = now });
        var cubs = AddRoom("Cubs", AgeGroup.Infant12To18Months);
        cubs.SleepCheckMinutes = 15;
        var bears = AddRoom("Bears", AgeGroup.DayCare3Years);
        bears.RestPeriodStartsAt = new TimeOnly(12, 30);
        bears.RestPeriodMinutes = 90;
        AddRoom("Robins", AgeGroup.PreschoolCare3YearsAndOlder);
        var club = AddRoom("Homework club", AgeGroup.OutOfSchoolCare);

        StaffMember AddStaff(string name, StaffKind kind, StaffQualification qualification, DateOnly start) =>
            Add(new StaffMember { FullName = name, Kind = kind, Qualification = qualification, StartDate = start, CreatedAtUtc = now });
        var dana = AddStaff("Dana Fox", StaffKind.Supervisor, StaffQualification.EarlyChildhoodEducatorLevel3, new(2023, 9, 5));
        var ann = AddStaff("Ann Low", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2, new(2024, 1, 8));
        ann.StandsInForSupervisor = true;
        ann.PinHash = new PasswordHasher<StaffMember>().HashPassword(ann, "2468");
        var ben = AddStaff("Ben Low", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel1, new(2024, 1, 8));
        AddStaff("Eli Moss", StaffKind.Employee, StaffQualification.None, today.AddDays(-5));
        AddStaff("Noor Ali", StaffKind.StudentOrVolunteer, StaffQualification.None, today.AddDays(-20)).TurnsEighteenOn = today.AddYears(1);
        AddStaff("Olive Roy", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel1, new(2023, 1, 9)).EndDate = today.AddMonths(-2);
        void AddCredential(StaffMember member, StaffCredentialKind kind, DateOnly issued, DateOnly? expires = null) => Add(new StaffCredential
        {
            StaffMemberId = member.Id, Kind = kind, IssuedOn = issued, ExpiresOn = expires, RecordedAtUtc = now, RecordedByName = "Olga Prairie",
        });
        AddCredential(dana, StaffCredentialKind.EceCertificate, new(2023, 6, 1));
        AddCredential(dana, StaffCredentialKind.FirstAid, today.AddYears(-1), today.AddYears(2));
        AddCredential(dana, StaffCredentialKind.VulnerableSectorCheck, today.AddMonths(-8));
        AddCredential(ben, StaffCredentialKind.EceCertificate, new(2022, 6, 1), today.AddMonths(-1));
        AddCredential(ben, StaffCredentialKind.FirstAid, today.AddYears(-4), today.AddYears(-1));
        AddCredential(ben, StaffCredentialKind.VulnerableSectorCheck, today.AddYears(-3).AddMonths(-1));

        // Trained on a policy of the centre's own, which changed since, and on two of Alberta's.
        Add(new CentrePolicy
        {
            PolicyKey = "own-bikes", Title = "Bikes and scooters", IsUsed = true, ChangedOn = yesterday, TrainedSince = yesterday, RepeatMonths = 12,
            Note = "Helmets for everyone", RecordedAtUtc = now, RecordedByName = "Olga Prairie",
        });
        var meeting = Add(new StaffTraining
        {
            HeldOn = today.AddMonths(-1), How = "Staff meeting on helmets", Policies = "own-bikes child-guidance emergencies", RecordedAtUtc = now, RecordedByName = "Olga Prairie",
        });
        foreach (var member in new[] { dana, ben })
        {
            Add(new StaffTrainingPerson { TrainingId = meeting.Id, StaffMemberId = member.Id });
        }

        Child AddChild(string first, string last, Room room, DateOnly born)
        {
            var child = Add(new Child { FirstName = first, LastName = last, RoomId = room.Id, DateOfBirth = born, StartDate = today.AddMonths(-2), CreatedAtUtc = now });
            var week = new ChildSchedule { ChildId = child.Id, StartsOn = today.AddMonths(-2), RecordedAtUtc = now, RecordedByName = "Olga Prairie" };
            foreach (var day in Enumerable.Range(1, 5))
            {
                week.Set((DayOfWeek)day, (new TimeOnly(8, 0), new TimeOnly(17, 0)));
            }
            Add(week);
            return child;
        }
        var ava = AddChild("Ava", "Lind", bears, today.AddMonths(-42));
        var bearCubs = Enumerable.Range(1, 9).Select(i => AddChild($"Bear{i}", "Lind", bears, today.AddMonths(-40))).Append(ava).ToList();
        var leo = AddChild("Leo", "Lind", cubs, today.AddMonths(-14));
        var mia = AddChild("Mia", "Lind", club, today.AddYears(-8));
        // Not here, and no usual week says whether she comes today: staff can find out on any day.
        Add(new Child { FirstName = "Bea", LastName = "Lind", RoomId = bears.Id, DateOfBirth = today.AddMonths(-41), StartDate = today.AddMonths(-2), CreatedAtUtc = now });

        // Ten in Bears with one educator, at Level 1: too few, and not certified as they need to be.
        void Attend(AttendanceKind kind, DateTimeOffset at, Child? child = null, StaffMember? member = null, Room? room = null) => Add(new AttendanceEvent
        {
            Kind = kind, ChildId = child?.Id, StaffMemberId = member?.Id, RoomId = room?.Id, OccurredAtUtc = at, ReceivedAtUtc = at,
        });
        foreach (var child in bearCubs)
        {
            Attend(AttendanceKind.ChildCheckedIn, At(yesterday, 8), child, room: bears);
            Attend(AttendanceKind.ChildCheckedOut, At(yesterday, 16), child);
            Attend(AttendanceKind.ChildCheckedIn, thisMorning, child, room: bears);
        }
        Attend(AttendanceKind.StaffSignedIn, At(yesterday, 8), member: ben, room: bears);
        Attend(AttendanceKind.StaffSignedOut, At(yesterday, 16), member: ben);
        Attend(AttendanceKind.StaffSignedIn, thisMorning, member: ben, room: bears);

        void Report(ReportEntry entry)
        {
            entry.ChildId = ava.Id;
            entry.ReceivedAtUtc = entry.OccurredAtUtc;
            Add(entry);
        }
        Report(new() { Kind = ReportEntryKind.Meal, Meal = MealKind.Lunch, Text = "Lentil soup", Eaten = AmountEaten.Most, OccurredAtUtc = At(yesterday, 11, 50) });
        Report(new() { Kind = ReportEntryKind.Nap, StartedAtUtc = At(yesterday, 12, 45), EndedAtUtc = At(yesterday, 14), OccurredAtUtc = At(yesterday, 14) });
        Report(new() { Kind = ReportEntryKind.Activity, Text = "Ramps and cars", OccurredAtUtc = At(yesterday, 10) });
        Add(new ReportSend { ChildId = ava.Id, Date = yesterday, SentAtUtc = At(yesterday, 17), IsScheduled = true, EntryCount = 3, EmailCount = 2 });

        // Ava's record, and her family.
        Add(new HealthAlert { ChildId = ava.Id, Kind = HealthAlertKind.Allergy, Name = "Peanuts", IsSevere = true, Instructions = "Give the auto-injector, then call 911.", CreatedAtUtc = now });
        Add(new PhotoConsent { ChildId = ava.Id, IsGiven = true, GivenBy = "Kim Lind", RecordedAtUtc = now });
        Add(new ImmunizationRecord { ChildId = ava.Id, Status = ImmunizationStatus.Record, ReceivedOn = today.AddMonths(-2), Note = "From the family", RecordedAtUtc = now, RecordedByName = "Olga Prairie" });
        var payers = new Dictionary<string, Contact>();
        foreach (var (language, email) in parents)
        {
            var contact = Add(new Contact
            {
                FullName = language == Languages.English ? "Kim Lind" : "Camille Lind", Phone = "403 555 0100", Email = email,
                UserId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync(), CreatedAtUtc = now,
            });
            Add(new ChildContact { ChildId = ava.Id, ContactId = contact.Id, Relationship = "Parent", IsGuardian = true, IsEmergencyContact = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now });
            payers[language] = contact;
        }
        var kim = payers[Languages.English];

        // A neighbour picks Ava up today, and Leo is away: what their families said.
        Add(new AttendanceNotice
        {
            ChildId = ava.Id, Kind = AttendanceNoticeKind.Pickup, FirstDay = today, LastDay = today, PersonName = "Omar Haddad", PersonRelationship = "Neighbour",
            ToldBy = "Kim Lind", Heard = HeardBy.FamilyPage, RecordedAtUtc = now, RecordedByName = "Kim Lind", RecordedByUserId = kim.UserId,
        });
        Add(new AttendanceNotice
        {
            ChildId = leo.Id, Kind = AttendanceNoticeKind.Away, FirstDay = today, LastDay = today.AddDays(3), Reason = AwayReason.Sick,
            ToldBy = "Kim Lind", Heard = HeardBy.Phone, RecordedAtUtc = now, RecordedByName = "Dana Fox",
        });
        var medication = Add(new MedicationAuthorization
        {
            ChildId = ava.Id, Medication = "Amoxicillin", Amount = "5 mL", Times = "13:30", Instructions = "With food", StartsOn = today.AddDays(-2), EndsOn = today.AddDays(5),
            AuthorizedAtUtc = now.AddDays(-2), AuthorizedByName = "Kim Lind", AuthorizedByRelationship = "Parent", AuthorizedByContactId = kim.Id,
        });
        Add(new MedicationDose { ChildId = ava.Id, AuthorizationId = medication.Id, GivenAtUtc = At(yesterday, 13, 30), RecordedAtUtc = At(yesterday, 13, 31), RecordedByName = "Ann Low" });
        var incident = Add(new Incident
        {
            ChildId = ava.Id, OccurredAtUtc = At(yesterday, 10, 30), Location = "Playground", WhatHappened = "Ava tripped on the edge of the sandbox.", Injury = "A small scrape on her knee.",
            FirstAid = "Washed and covered.", WhoWasTold = "Dana Fox", RecordedAtUtc = At(yesterday, 10, 40), RecordedByName = "Ann Low", FamilyEmailedAtUtc = At(yesterday, 10, 41), FamilyEmailCount = 1,
        });
        var thread = Add(new MessageThread { ChildId = ava.Id, CreatedAtUtc = now.AddHours(-3) });
        Add(new Message { ThreadId = thread.Id, SentAtUtc = now.AddHours(-3), FromFamily = true, SenderName = "Kim Lind", Text = "She slept well." });
        var observation = Add(new Observation
        {
            ObservedOn = yesterday, Text = "Built a ramp from blocks and rolled cars down it.", Foundations = LearningFoundation.PlayAndPlayfulness | LearningFoundation.CommunicationAndLiteracies,
            SharedWithFamily = true, RecordedAtUtc = now, RecordedByName = "Ann Low",
        });
        Add(new ObservationChild { ObservationId = observation.Id, ChildId = ava.Id });
        foreach (var day in new[] { today, PlannerRules.MondayOf(today).AddDays(7) })
        {
            Add(new PlannedActivity { RoomId = bears.Id, Day = day, Title = "Ramps and cars", Description = "Blocks and ramps", Foundations = LearningFoundation.PlayAndPlayfulness, PlannedAtUtc = now, PlannedByName = "Ann Low" });
        }

        // The calendar: an event today, the repair, and a storm in the month the claim opens on.
        CalendarDay InCalendar(CalendarEntry entry) => Add(new CalendarDay
        {
            Kind = entry.Kind, FirstDay = entry.FirstDay, LastDay = entry.LastDay, Title = entry.Title, StartsAt = entry.StartsAt, EndsAt = entry.EndsAt, Note = entry.Note,
            IsUnplanned = entry.IsUnplanned, CreatedAtUtc = now, CreatedByName = "Dana Fox",
        });
        InCalendar(new(Guid.Empty, CalendarKind.Event, today, today, "Class photos", new(9, 0), Note: "Siblings are welcome"));
        InCalendar(Repair).Tell(now);
        InCalendar(new(Guid.Empty, CalendarKind.Closed, new(yesterday.Year, yesterday.Month, 1), new(yesterday.Year, yesterday.Month, 1), "Snowstorm", IsUnplanned: true));

        // An outing in three days, which one family of the ten answered.
        var library = Add(new Outing
        {
            Kind = OutingKind.OneDay, Place = "Public library", Activity = "Story time", Day = today.AddDays(3), LeavesAt = new(9, 30), BackAt = new(11, 30),
            Transportation = "On foot, 10 minutes", Supervision = "3 staff", Contact = "403 555 0140", CreatedAtUtc = now, CreatedByName = "Dana Fox",
        });
        Add(new OutingRoom { OutingId = library.Id, RoomId = bears.Id });
        Add(new OutingConsent { OutingId = library.Id, ChildId = bearCubs[0].Id, MayGo = true, SignedByName = "Kim Lind", SignedOn = today, RecordedAtUtc = now, RecordedByName = "Dana Fox" });

        // Ava's plan, which nobody agreed to yet, so the parent's page has its form.
        Add(new IndividualPlan
        {
            ChildId = ava.Id, SevereAllergy = true, Condition = "Allergy to peanuts", Signs = "Hives", Steps = "Give the auto-injector, then call 911.",
            Medication = "Auto-injector, in the red bag", MedicationExpiresOn = today.AddDays(20), CarriedBy = "Staff only", CreatedAtUtc = now, CreatedByName = "Dana Fox",
        });

        // What each parent raised on their page, answered, and one said by phone that waits too long, so Inspection has it.
        ParentConcern Concern(string by, ConcernWay way, string text, int daysAgo, Guid? childId = null, Guid? contactId = null) => Add(new ParentConcern
        {
            ChildId = childId, ContactId = contactId, RaisedByName = by, Way = way, RaisedAtUtc = now.AddDays(-daysAgo), Text = text, AnswerDueOn = today.AddDays(2 - daysAgo),
            RecordedAtUtc = now.AddDays(-daysAgo), RecordedByName = way == ConcernWay.InAlaga ? null : "Dana Fox",
        });
        var concerns = payers.Values.Select(payer => Concern(payer.FullName, ConcernWay.InAlaga, "Her coat stayed at the centre.", 1, ava.Id, payer.Id)).ToList();
        foreach (var concern in concerns)
        {
            Add(new ParentConcernEntry { ConcernId = concern.Id, Kind = ConcernEntryKind.Answer, Text = "It was in her cubby.", Way = ConcernWay.InAlaga, HappenedOn = today, RecordedAtUtc = now, ByName = "Dana Fox" });
        }
        Concern("Omar Haddad", ConcernWay.ByPhone, "The gate sticks.", 9);

        // The schedule, with a day too thin; the menu; the news; a drill overdue; a roll call; a document nobody has signed.
        var monday = PlannerRules.MondayOf(today);
        foreach (var day in new[] { monday, monday.AddDays(7) })
        {
            Add(new StaffShift { StaffMemberId = ben.Id, RoomId = bears.Id, Day = day, StartsAt = new(8, 0), EndsAt = new(16, 0), BreakMinutes = 30, PlannedAtUtc = now, PlannedByName = "Dana Fox" });
        }
        Add(new TimePunch { StaffMemberId = ben.Id, Kind = TimePunchKind.ClockIn, AtUtc = At(yesterday, 8), RecordedByName = "Ben Low" });
        Add(new TimeOffRequest { StaffMemberId = ben.Id, FirstDay = today.AddDays(10), LastDay = today.AddDays(11), Note = "Family visit", RequestedAtUtc = now, RequestedByName = "Ben Low", State = TimeOffState.Requested });
        var firstOfMonth = new DateOnly(today.Year, today.Month, 1);
        foreach (var month in new[] { firstOfMonth, firstOfMonth.AddMonths(1) })
        {
            Add(new MenuPublication { Month = month, PublishedAtUtc = now, PublishedByName = "Dana Fox" });
        }
        foreach (var day in Enumerable.Range(0, 7).Select(monday.AddDays))
        {
            Add(new MenuItem { Date = day, Meal = MealKind.Lunch, Food = "Lentil soup", CreatedAtUtc = now });
        }
        var announcement = Add(new Announcement
        {
            Title = "Skating on Friday", Text = "Bring a helmet.", SendAtLocal = yesterday.ToDateTime(new TimeOnly(9, 0)), TimeZoneId = Alberta.Id, CreatedAtUtc = At(yesterday, 9), CreatedByName = "Dana Fox",
            SentAtUtc = At(yesterday, 9), EmailCount = 2,
        });
        Add(new AnnouncementRecipient { AnnouncementId = announcement.Id, ChildId = ava.Id });
        Add(new SafetyDrill { Kind = SafetyDrillKind.FireDrill, HeldAtUtc = At(today.AddDays(-65), 10), DurationSeconds = 150, ChildrenCount = 12, StaffCount = 4, RecordedAtUtc = now, RecordedByName = "Dana Fox" });
        var rollCall = Add(new EmergencyRollCall { Reason = "Fire alarm", StartedAtUtc = At(yesterday, 10), StartedByName = "Dana Fox", EndedAtUtc = At(yesterday, 10, 9), EndedByName = "Dana Fox" });
        Add(new EmergencyRollCallEntry
        {
            RollCallId = rollCall.Id, Kind = RollCallPersonKind.Child, PersonId = ava.Id, Name = "Ava Lind", RoomId = bears.Id, RoomName = "Bears", AccountedAtUtc = At(yesterday, 10, 4), AccountedByName = "Dana Fox",
        });
        // Two incidents to report: an allegation, with a safety plan to approve, and a closure nobody has reported.
        ReportableIncident StartReport(ReportableIncidentKind kind, string what) => Add(new ReportableIncident
        {
            Kind = kind, PoliceInvolved = kind is ReportableIncidentKind.AbuseOrNeglect, OccurredAtUtc = At(yesterday, 9), AwareAtUtc = At(yesterday, 9, 5), WhatHappened = what,
            ActionTaken = "Phoned the families.", StartedAtUtc = At(yesterday, 9, 30), StartedByName = "Dana Fox",
        });
        var allegation = StartReport(ReportableIncidentKind.AbuseOrNeglect, "A parent said a staff member grabbed their child's arm.");
        StartReport(ReportableIncidentKind.Closure, "The furnace failed.");
        foreach (var kind in new[] { ReportableIncidentStepKind.Reported, ReportableIncidentStepKind.SafetyPlanAskedFor, ReportableIncidentStepKind.Update })
        {
            Add(new ReportableIncidentStep
            {
                ReportableIncidentId = allegation.Id, Kind = kind, DoneAtUtc = At(yesterday, 10), Note = kind is ReportableIncidentStepKind.Update ? "The officer visits tomorrow." : null,
                RecordedAtUtc = At(yesterday, 10, 5), RecordedByName = "Dana Fox",
            });
        }
        var handbook = "%PDF-1.4 handbook"u8.ToArray();
        Add(new CentreDocument
        {
            Kind = DocumentKind.ParentHandbook, Version = 1, Title = "Family handbook", FileName = "handbook.pdf", Content = handbook, Sha256 = SHA256.HashData(handbook), PublishedAtUtc = now.AddDays(-20), PublishedByName = "Dana Fox",
        });

        // The price list, with Ava's lunch and lower fee, and Mia's subsidy. Leo and Mia have nobody to send an invoice to.
        CentreFee Price(FeeKind kind, string? name, decimal amount, bool eachTime = false)
        {
            var fee = Add(new CentreFee { Kind = kind, Name = name, IsEachTime = eachTime, RecordedAtUtc = now, RecordedByName = "Olga Prairie" });
            Add(new FeePrice { FeeId = fee.Id, StartsOn = firstOfMonth, Amount = amount, RecordedAtUtc = now, RecordedByName = "Olga Prairie" });
            return fee;
        }
        Price(FeeKind.FullTime, null, 326.25m);
        Price(FeeKind.OutOfSchool, "After school", 410);
        var zoo = Price(FeeKind.FieldTrips, "Zoo trip", 22.50m, eachTime: true);
        Add(new ServiceChoice
        {
            ChildId = ava.Id, FeeId = Price(FeeKind.Meals, "Hot lunch", 45).Id, FirstMonth = firstOfMonth, AgreedByName = "Kim Lind", AgreedOn = today, RecordedAtUtc = now, RecordedByName = "Olga Prairie",
        });
        Add(new ChildBilling { ChildId = ava.Id, StartsOn = firstOfMonth, OwnAmount = 300, Reason = "Second child", RecordedAtUtc = now, RecordedByName = "Olga Prairie" });
        Add(new ChildSubsidy
        {
            ChildId = mia.Id, FirstMonth = firstOfMonth, LastMonth = firstOfMonth.AddMonths(11), Amount = 366, Reference = "CC-204", RecordedAtUtc = now, RecordedByName = "Olga Prairie",
        });
        // A late pick-up that waits for the next invoice, and a trip that is on one.
        Add(new ChildCharge { ChildId = ava.Id, Kind = ChargeKind.LatePickUp, ChargedOn = today, Amount = 20, RecordedAtUtc = now, RecordedByName = "Olga Prairie" });
        var trip = Add(new ChildCharge
        {
            ChildId = ava.Id, Kind = ChargeKind.Service, FeeId = zoo.Id, ChargedOn = today, Amount = 22.50m, AgreedByName = "Kim Lind", AgreedOn = today, RecordedAtUtc = now, RecordedByName = "Olga Prairie",
        });
        var invoice = Add(new Invoice
        {
            Number = 1, Month = BillingCalendar.DefaultMonth(today), PayerContactId = kim.Id, PayerName = "Kim Lind", CentreName = "Bow Valley", HowToPay = "E-transfer to pay@bowvalley.test", IssuedOn = today,
            DueOn = today.AddDays(7), Total = 22.50m, IssuedAtUtc = now, IssuedByName = "Olga Prairie", EmailedAtUtc = now, EmailedTo = "kim.lind@test.alaga.test",
        });
        Add(new InvoiceLine
        {
            InvoiceId = invoice.Id, Position = 1, ChildId = ava.Id, ChildName = "Ava Lind", Kind = BillLineKind.Charge, Charge = ChargeKind.Service, Name = "Zoo trip", ChargedOn = today, Amount = 22.50m,
            ChargeId = trip.Id, BilledFor = $"charge:{trip.Id:N}",
        });
        // Her other parent pays for her care, and reads it in French.
        var care = new BillLine(BillLineKind.Care, 300, FeeKind.FullTime);
        var camilles = Add(new Invoice
        {
            Number = 2, Month = invoice.Month, PayerContactId = payers[Languages.French].Id, PayerName = "Camille Lind", CentreName = "Bow Valley", IssuedOn = today, DueOn = today.AddDays(7), Total = 300,
            IssuedAtUtc = now, IssuedByName = "Olga Prairie",
        });
        Add(new InvoiceLine
        {
            InvoiceId = camilles.Id, Position = 1, ChildId = ava.Id, ChildName = "Ava Lind", Kind = care.Kind, Fee = care.Fee, Amount = care.Amount,
            BilledFor = InvoiceLineRow.KeyOf(care, centreId, ava.Id, invoice.Month),
        });
        var invoices = new Dictionary<string, Guid> { [Languages.English] = invoice.Id, [Languages.French] = camilles.Id };
        // Kim paid more than hers asks for.
        Add(new FamilyPayment
        {
            PayerContactId = kim.Id, PaidOn = today, Method = PaymentMethod.ETransfer, Amount = 50, Reference = "CA3x7", RecordedAtUtc = now, RecordedByName = "Olga Prairie",
        });

        // The waitlist: Theo, waiting; June, with an offer to answer; and Ava's place, accepted, with the forms to fill in.
        Inquiry Ask(string first, string last, byte[]? hash = null) => Add(new Inquiry
        {
            ChildFirstName = first, ChildLastName = last, ChildDateOfBirth = today.AddMonths(-30), WantedStartDate = today.AddMonths(1), Days = CareDays.Weekdays, ParentName = $"Kim {last}",
            // Long, as real ones are: it has to break on a phone.
            ParentEmail = $"kimberley-anne.{last}.featherstone@test.alaga.test", Notes = "Mornings are best.", ReceivedAtUtc = now.AddDays(-9), PositionLinkHash = hash,
        });
        PlaceOffer Offer(Inquiry inquiry, byte[] hash, OfferAnswer? answer = null) => Add(new PlaceOffer
        {
            InquiryId = inquiry.Id, RoomId = bears.Id, StartDate = today.AddMonths(1), Days = CareDays.Weekdays, AnswerBy = today.AddDays(7), OfferedAtUtc = now.AddDays(-1), OfferedByName = "Dana Fox", AnswerLinkHash = hash,
            Answer = answer, AnsweredAtUtc = answer is null ? null : now,
        });
        var waitlist = WaitlistLinks.Create();
        Ask("Theo", "Park", waitlist.Hash);
        var offer = WaitlistLinks.Create();
        Offer(Ask("June", "Reyes"), offer.Hash);
        var forms = new Dictionary<string, Guid>();
        foreach (var (language, email) in parents)
        {
            var asked = Ask("Ava", "Lind");
            (asked.ClosedAtUtc, asked.ClosedReason, asked.ClosedByName) = (now, "Accepted a place", "Kim Lind");
            forms[language] = Add(new EnrollmentForm
            {
                PlaceOfferId = Offer(asked, WaitlistLinks.Create().Hash, OfferAnswer.Accepted).Id, UserId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync(),
                ChildFirstName = "Ava", ChildLastName = "Lind", ChildDateOfBirth = ava.DateOfBirth, Allergies = "Peanuts", AllergyIsSevere = true,
                PeopleJson = EnrollmentFormRules.Serialize([new EnrollmentPerson("Kim Lind", "Parent", "403 555 0100", null, true, true, true)]), CreatedAtUtc = now,
            }).Id;
        }

        var front = Add(new ClassroomTablet { Name = "Front door", SecretHash = RandomNumberGenerator.GetBytes(32), RegisteredAtUtc = now });
        var signUp = WaitlistLinks.Create();
        db.SignUpRequests.Add(new SignUpRequest
        {
            Id = Guid.NewGuid(), OrganisationName = "Prairie Child Care", OwnerName = "Olga Prairie", Email = $"olga-{Guid.NewGuid():N}@test.alaga.test", LinkHash = signUp.Hash, RequestedAtUtc = now, ExpiresAtUtc = now.AddDays(1),
        });
        await db.SaveChangesAsync();
        return new(organisation, ava.Id, mia.Id, ben.Id, bears.Id, incident.Id, rollCall.Id, allegation.Id, kim.Id, signUp.Token, waitlist.Token, offer.Token, owners, parents, forms, invoices, front.SecretHash, library.Id, concerns[0].Id);
    }
}
