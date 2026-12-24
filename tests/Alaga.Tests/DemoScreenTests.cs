using System.Text.RegularExpressions;
using Alaga.Data.Entities;
using Alaga.Web.Safety;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// The demo on the public website (/demo): one made-up day at a childcare centre, which a visitor sees as each of the people
/// there. There is a centre in Calgary and one in Toronto, and it opens on the one in the visitor's time zone's province.
/// It runs wholly in the browser, so nothing here touches the database. <c>PublicDemoTests</c> holds its numbers to the
/// app's rules.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class DemoScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    // What went wrong on a page, and whatever a page asked for besides the website's own files.
    private readonly List<string> wrong = [];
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
    public async Task AVisitor_OpensItFromTheHomePage_AndSeesTheDayAsEachPerson_WithoutSigningIn()
    {
        var page = await NewPageAsync(1280, 860);
        await page.GotoAsync(WebUrl("/"));
        await page.GetByRole(AriaRole.Link, new() { Name = "Try the demo" }).ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new Regex(@"/demo(#[\w-]+)?$"));
        await Assertions.Expect(page).ToHaveTitleAsync("Try the demo · Alaga");

        await SeeTheDayAsEachAsync(
            page,
            ("Educator", "Caleb Ross", "Foxes tablet"),
            ("Parent", "Sara Lindgren", "Poppy Lindgren"),
            ("Owner", "Marisol Keane", "Centres"),
            ("Regional manager", "Devon Achterberg", "Centres"),
            ("Billing admin", "Owen Baptiste", "Billing"),
            ("New family", "Tessa Moreau", "Ask Prairie Sky Calgary about a place"),
            ("Director", "Priya Nair", "Attendance"));

        // The browser's own Back goes through the people too, and its foot leads to the rest of the website.
        await page.GoBackAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "You are Tessa Moreau" })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Alberta rules" }).ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(WebUrl("/alberta"));
        Assert.Empty(wrong);
    }

    [Fact]
    public async Task AVisitorInOntario_SeesTheDayInToronto_WhichWaitsForThem_WhileTheyLookAtTheOneInCalgary()
    {
        var page = await NewPageAsync(1280, 860, "America/Toronto");
        await page.GotoAsync(WebUrl("/"));
        await page.GetByRole(AriaRole.Link, new() { Name = "Try the demo" }).ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(new Regex(@"/demo#ontario(-[\w-]+)?$"));
        await SeeTheDayAsEachAsync(
            page,
            ("Parent", "Ana Santos", "Maya Santos"),
            ("Owner", "Colette Adair", "Centres"),
            ("Regional manager", "Tobias Renner", "Centres"),
            ("New family", "Meera Rao", "Ask Sunrise Main Street about a place"),
            ("Director", "Grace Mensah", "Attendance"),
            ("Educator", "Liam Fraser", "Busy Bees tablet"));

        // Eight toddlers need two staff, but one is enough while the ratio is reduced for their rest period.
        var tablet = await UnlockAsync(page, "Liam Fraser", "Busy Bees");
        await tablet.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Keisha Rowe" }).GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
        var tooFew = tablet.GetByText("Busy Bees needs 2 staff for 8 children; 1 signed in.");
        await Assertions.Expect(tooFew).ToBeVisibleAsync();

        var provinces = page.GetByRole(AriaRole.Group, new() { Name = "Which province's centre to see" });
        await provinces.GetByRole(AriaRole.Button, new() { Name = "Alberta" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "You are Caleb Ross" })).ToBeVisibleAsync();
        await Assertions.Expect(tooFew).ToHaveCountAsync(0);
        await provinces.GetByRole(AriaRole.Button, new() { Name = "Ontario" }).ClickAsync();
        await Assertions.Expect(tooFew).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Nap", Exact = true }).ClickAsync();
        await Assertions.Expect(tablet.GetByText("Reduced toddler ratio 1:8 until 2:30 PM, groups of up to 15")).ToBeVisibleAsync();
        await Assertions.Expect(tooFew).ToHaveCountAsync(0);

        await page.GetByRole(AriaRole.Link, new() { Name = "Ontario rules" }).ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(WebUrl("/rules"));
        Assert.Empty(wrong);
    }

    /// <summary>O. Reg. 137/15, s. 38(1): the ministry's report is due in 24 hours, and its summary stays up for ten business days.</summary>
    [Fact]
    public async Task AnOutbreakInToronto_IsReportedInTime_AndItsSummaryStaysUp_AsLongAsTheAppCounts()
    {
        var page = await NewPageAsync(1280, 860, "America/Toronto");
        await page.GotoAsync(WebUrl("/demo#ontario-director-safety"));
        var office = page.GetByRole(AriaRole.Region, new() { Name = "Grace Mensah, Director" });
        await office.GetByRole(AriaRole.Button, new() { Name = SeriousOccurrenceRules.Describe(SeriousOccurrenceCategory.UnplannedDisruption, "Outbreak") }).ClickAsync();
        await Assertions.Expect(office.GetByText("19 h 5 min left to report to the ministry: due by December 24, 2026 at 6:40 AM.")).ToBeVisibleAsync();

        var today = new DateOnly(2026, 12, 23);
        await Assertions.Expect(office.GetByText(SeriousOccurrenceRules.PostingText(SeriousOccurrenceRules.Posting(today, recorded: false)))).ToBeVisibleAsync();

        var steps = office.GetByRole(AriaRole.Listitem);
        var report = steps.Filter(new() { HasText = "Report it to the ministry" });
        await report.GetByRole(AriaRole.Button, new() { Name = "Mark done" }).ClickAsync();
        await report.GetByLabel("CCLS report number").FillAsync("DEMO-SO-1101");
        await report.GetByRole(AriaRole.Button, new() { Name = "Record it as done" }).ClickAsync();
        await Assertions.Expect(office.GetByText("Reported to the ministry December 23, 2026 at 11:35 AM, within the 24 hours.")).ToBeVisibleAsync();

        // The summary is written before it goes up.
        await office.GetByRole(AriaRole.Button, new() { Name = "Prepare the posting notice" }).ClickAsync();
        await office.GetByLabel("Summary of the report").FillAsync("A stomach illness in one preschool room.");
        await office.GetByRole(AriaRole.Button, new() { Name = "Save the notice" }).ClickAsync();
        var post = steps.Filter(new() { HasText = "Post a summary of the report" });
        await post.GetByRole(AriaRole.Button, new() { Name = "Mark done" }).ClickAsync();
        await post.GetByRole(AriaRole.Button, new() { Name = "Record it as done" }).ClickAsync();
        // On the page, and on the notice itself.
        await Assertions.Expect(office.GetByText(SeriousOccurrenceRules.PostingText(SeriousOccurrenceRules.Posting(today, recorded: true)))).ToHaveCountAsync(2);
        Assert.Empty(wrong);
    }

    [Fact]
    public async Task ALunchLoggedOnTheTablet_ReachesTheFamily_AndIsGoneOnceThePageIsLoadedAgain()
    {
        var page = await NewPageAsync(1280, 860);
        await page.GotoAsync(WebUrl("/demo#parent-child"));
        var family = page.GetByRole(AriaRole.Region, new() { Name = "Sara Lindgren, Parent" });
        var lunch = family.GetByText(new Regex(@"^Lunch: .+\. Ate all\.$"));
        await Assertions.Expect(family.GetByText("At the centre since")).ToBeVisibleAsync();
        await Assertions.Expect(lunch).ToHaveCountAsync(0);

        await Person(page, "Educator").ClickAsync();
        var tablet = await UnlockAsync(page);
        await tablet.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Poppy Lindgren" }).GetByRole(AriaRole.Button, new() { Name = "Report" }).ClickAsync();
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Add an entry" }).ClickAsync();
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();

        await Person(page, "Parent").ClickAsync();
        await Assertions.Expect(lunch).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("1 of 9 done")).ToBeVisibleAsync();

        await page.ReloadAsync();
        await Assertions.Expect(family.GetByText("At the centre since")).ToBeVisibleAsync();
        await Assertions.Expect(lunch).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByText("0 of 9 done")).ToBeVisibleAsync();
        Assert.Equal(0, await page.EvaluateAsync<int>("() => localStorage.length + sessionStorage.length + document.cookie.length"));
        Assert.Empty(wrong);
    }

    [Fact]
    public async Task SideBySide_TheOfficeSeesARoomGoOverRatio_AsSoonAsTheTabletDoes()
    {
        var page = await NewPageAsync(1600, 900);
        await page.GotoAsync(WebUrl("/demo"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Side by side" }).ClickAsync();
        var office = page.GetByRole(AriaRole.Region, new() { Name = "Priya Nair, Director" });
        await Assertions.Expect(page.GetByRole(AriaRole.Region, new() { Name = "Sara Lindgren, Parent" })).ToBeVisibleAsync();
        await Assertions.Expect(office.GetByText("Over ratio")).ToHaveCountAsync(0);

        // Seven children of 19 months to under 3 years need two staff.
        var tablet = await UnlockAsync(page);
        await tablet.GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Hannah Weiss" }).GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();

        await Assertions.Expect(tablet.GetByText("Foxes needs 2 staff for 7 children; 1 signed in.")).ToBeVisibleAsync();
        await Assertions.Expect(office.GetByText("Over ratio").First).ToBeVisibleAsync();
        Assert.Empty(wrong);
    }

    /// <summary>Ontario's centres have no billing admin: the app doesn't make invoices there yet.</summary>
    [Theory]
    [InlineData("alberta", 7)]
    [InlineData("ontario", 6)]
    public async Task OnAPhone_NobodysPage_IsWiderThanTheScreen(string province, int count)
    {
        var page = await NewPageAsync(390, 844);
        await page.GotoAsync(WebUrl($"/demo#{province}"));
        var people = page.GetByRole(AriaRole.Group, new() { Name = "Who you are" }).GetByRole(AriaRole.Button);
        await Assertions.Expect(people).ToHaveCountAsync(count);

        for (var i = 0; i < count; i++)
        {
            await people.Nth(i).ClickAsync();
            await Assertions.Expect(people.Nth(i)).ToHaveAttributeAsync("aria-pressed", "true");
            Assert.InRange(await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth"), 1, 390);
        }
        Assert.Empty(wrong);
    }

    private static ILocator Person(IPage page, string role) =>
        page.GetByRole(AriaRole.Group, new() { Name = "Who you are" }).GetByRole(AriaRole.Button, new() { Name = role });

    /// <summary>Each person, and the page they start on.</summary>
    private static async Task SeeTheDayAsEachAsync(IPage page, params (string Role, string Name, string Heading)[] people)
    {
        await Assertions.Expect(page.GetByRole(AriaRole.Group, new() { Name = "Who you are" }).GetByRole(AriaRole.Button)).ToHaveCountAsync(people.Length);
        foreach (var (role, name, heading) in people)
        {
            await Person(page, role).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = $"You are {name}" })).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Region, new() { Name = $"{name}, {role}" }).GetByRole(AriaRole.Heading, new() { Name = heading, Level = 1 })).ToBeVisibleAsync();
        }
    }

    /// <summary>The educator unlocks the classroom tablet with a PIN, which the demo tells the visitor.</summary>
    private static async Task<ILocator> UnlockAsync(IPage page, string name = "Caleb Ross", string room = "Foxes")
    {
        var tablet = page.GetByRole(AriaRole.Region, new() { Name = $"{name}, Educator" });
        var educator = tablet.GetByRole(AriaRole.Button, new() { Name = name });
        if (await educator.IsVisibleAsync())
        {
            await educator.ClickAsync();
            foreach (var digit in "1357")
            {
                await tablet.GetByRole(AriaRole.Button, new() { Name = $"{digit}", Exact = true }).ClickAsync();
            }
        }
        await Assertions.Expect(tablet.GetByRole(AriaRole.Heading, new() { Name = room, Level = 1 })).ToBeVisibleAsync();
        return tablet;
    }

    /// <summary>A visitor's browser, at noon on a Wednesday in Calgary: the demo's day is the visitor's own.</summary>
    private async Task<IPage> NewPageAsync(int width, int height, string timeZone = "America/Edmonton")
    {
        var context = await browser.NewContextAsync(new()
        {
            IgnoreHTTPSErrors = true, TimezoneId = timeZone, ViewportSize = new() { Width = width, Height = height },
        });
        var page = await context.NewPageAsync();
        await page.Clock.SetFixedTimeAsync(new DateTime(2026, 12, 23, 19, 0, 0, DateTimeKind.Utc));
        page.PageError += (_, error) => wrong.Add(error);
        page.Console += (_, message) =>
        {
            if (message.Type == "error" && IsDemo(page.Url))
            {
                wrong.Add(message.Text);
            }
        };
        page.Request += (_, request) =>
        {
            // The other pages of the website take their fonts from Google.
            if (IsDemo(request.Frame.Url) && !request.IsNavigationRequest && (request.Method != "GET" || !request.Url.StartsWith(WebUrl("/"), StringComparison.Ordinal)))
            {
                wrong.Add($"{request.Method} {request.Url}");
            }
        };
        return page;
    }

    private static bool IsDemo(string address) => new Uri(address).AbsolutePath == "/demo";

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
