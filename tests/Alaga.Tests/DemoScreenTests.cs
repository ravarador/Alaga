using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// The demo on the public website (/demo): one made-up day at a childcare centre, which a visitor sees as seven people.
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

        // Each person, and the page they start on.
        foreach (var (role, name, heading) in new[]
        {
            ("Educator", "Caleb Ross", "Foxes tablet"),
            ("Parent", "Sara Lindgren", "Poppy Lindgren"),
            ("Owner", "Marisol Keane", "Centres"),
            ("Regional manager", "Devon Achterberg", "Centres"),
            ("Billing admin", "Owen Baptiste", "Billing"),
            ("New family", "Tessa Moreau", "Ask Prairie Sky Calgary about a place"),
            ("Director", "Priya Nair", "Attendance"),
        })
        {
            await Person(page, role).ClickAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = $"You are {name}" })).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Region, new() { Name = $"{name}, {role}" }).GetByRole(AriaRole.Heading, new() { Name = heading, Level = 1 })).ToBeVisibleAsync();
        }

        // The browser's own Back goes through the people too, and its foot leads to the rest of the website.
        await page.GoBackAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "You are Tessa Moreau" })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Alberta rules" }).ClickAsync();
        await Assertions.Expect(page).ToHaveURLAsync(WebUrl("/alberta"));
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

    [Fact]
    public async Task OnAPhone_NobodysPage_IsWiderThanTheScreen()
    {
        var page = await NewPageAsync(390, 844);
        await page.GotoAsync(WebUrl("/demo"));
        var people = page.GetByRole(AriaRole.Group, new() { Name = "Who you are" }).GetByRole(AriaRole.Button);
        await Assertions.Expect(people).ToHaveCountAsync(7);

        for (var i = 0; i < 7; i++)
        {
            await people.Nth(i).ClickAsync();
            await Assertions.Expect(people.Nth(i)).ToHaveAttributeAsync("aria-pressed", "true");
            Assert.InRange(await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth"), 1, 390);
        }
        Assert.Empty(wrong);
    }

    private static ILocator Person(IPage page, string role) =>
        page.GetByRole(AriaRole.Group, new() { Name = "Who you are" }).GetByRole(AriaRole.Button, new() { Name = role });

    /// <summary>Caleb unlocks the classroom tablet with his PIN, which the demo tells the visitor.</summary>
    private static async Task<ILocator> UnlockAsync(IPage page)
    {
        var tablet = page.GetByRole(AriaRole.Region, new() { Name = "Caleb Ross, Educator" });
        var caleb = tablet.GetByRole(AriaRole.Button, new() { Name = "Caleb Ross" });
        if (await caleb.IsVisibleAsync())
        {
            await caleb.ClickAsync();
            foreach (var digit in "1357")
            {
                await tablet.GetByRole(AriaRole.Button, new() { Name = $"{digit}", Exact = true }).ClickAsync();
            }
        }
        await Assertions.Expect(tablet.GetByRole(AriaRole.Heading, new() { Name = "Foxes", Level = 1 })).ToBeVisibleAsync();
        return tablet;
    }

    /// <summary>A visitor's browser, at lunchtime on a Wednesday in Calgary: the demo's day is the visitor's own.</summary>
    private async Task<IPage> NewPageAsync(int width, int height)
    {
        var context = await browser.NewContextAsync(new()
        {
            IgnoreHTTPSErrors = true, TimezoneId = "America/Edmonton", ViewportSize = new() { Width = width, Height = height },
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
