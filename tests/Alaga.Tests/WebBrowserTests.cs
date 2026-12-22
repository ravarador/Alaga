using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Shared.Reports;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>Opens the web app in Chromium and checks what a person sees on the website and status pages.</summary>
[Collection(AspireAppCollection.Name)]
public class WebBrowserTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private IPlaywright playwright = null!;
    private IBrowser browser = null!;

    public async Task InitializeAsync()
    {
        // Downloads Chromium the first time; does nothing once it's installed.
        var exitCode = Microsoft.Playwright.Program.Main(["install", "chromium"]);
        Assert.Equal(0, exitCode);

        playwright = await Playwright.CreateAsync();
        browser = await playwright.Chromium.LaunchAsync(new()
        {
            // The app runs on localhost; never send its traffic through a machine-wide proxy.
            Args = ["--no-proxy-server"],
        });
    }

    public async Task DisposeAsync()
    {
        await browser.DisposeAsync();
        playwright.Dispose();
    }

    [Fact]
    public async Task WebsiteShowsProductAndLinksToEveryPage()
    {
        var page = await NewPageAsync();
        var scriptErrors = new List<string>();
        page.PageError += (_, error) => scriptErrors.Add(error);

        var response = await page.GotoAsync(WebUrl("/"));

        Assert.NotNull(response);
        Assert.True(response.Ok, $"Home page returned {response.Status}");
        Assert.StartsWith("Alaga", await page.TitleAsync());
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Childcare management software, built for Ontario and Alberta.");

        var nav = page.GetByRole(AriaRole.Navigation, new() { Name = "Main" });
        await nav.GetByRole(AriaRole.Link, new() { Name = "A day in the app" }).ClickAsync();
        await page.WaitForURLAsync("**/day");
        await Assertions.Expect(page.Locator("header nav a[aria-current=page]")).ToHaveTextAsync("A day in the app");

        await nav.GetByRole(AriaRole.Link, new() { Name = "Product" }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/"));
        Assert.Empty(scriptErrors);
    }

    /// <summary>
    /// The home page shows one sample centre at a time, in Ontario or in Alberta, and the same switch
    /// stands above the sample screen, the ratio demo and the rules. The demo says of a room what the
    /// app's own guard says of it.
    /// </summary>
    [Fact]
    public async Task HomePageShowsTheProvinceTheVisitorChooses()
    {
        // For a visitor who asked for less motion, the demo stands still at the moment a room is over.
        var page = await NewPageAsync(new() { TimezoneId = "America/Toronto", ReducedMotion = ReducedMotion.Reduce });
        var scriptErrors = new List<string>();
        page.PageError += (_, error) => scriptErrors.Add(error);
        var inOntario = page.Locator("#ov").GetByText("Maple Street Childcare");
        var inAlberta = page.Locator("#ov").GetByText("Prairie Sky Calgary");
        var chosen = page.Locator(".seg button[aria-pressed=true]");
        var warning = page.Locator("#toast");

        await page.GotoAsync(WebUrl("/"));
        await Assertions.Expect(inOntario).ToBeVisibleAsync();
        await Assertions.Expect(inAlberta).ToBeHiddenAsync();
        await Assertions.Expect(chosen).ToHaveTextAsync(["Ontario", "Ontario", "Ontario"]);
        await Assertions.Expect(warning).ToContainTextAsync(GuardSays(OntarioRules.Pack2015, OntarioRules.Ratios2015, "Toddler 2", AgeGroup.Toddler, children: 11, staff: 2));
        await Assertions.Expect(page.Locator("#ratio")).ToHaveTextAsync("Toddler 2: within ratio, room for 1 more");

        await page.Locator("#ontario").GetByRole(AriaRole.Button, new() { Name = "Alberta" }).ClickAsync();
        await Assertions.Expect(inAlberta).ToBeVisibleAsync();
        await Assertions.Expect(inOntario).ToBeHiddenAsync();
        await Assertions.Expect(chosen).ToHaveTextAsync(["Alberta", "Alberta", "Alberta"]);
        await Assertions.Expect(warning).ToContainTextAsync(GuardSays(AlbertaRules.Pack2021, AlbertaRules.Ratios2021, "Foxes", AgeGroup.DayCare19MonthsTo2Years, children: 7, staff: 1));
        await Assertions.Expect(page.Locator("#ratio")).ToHaveTextAsync("Foxes: within ratio, room for 5 more");
        await Assertions.Expect(page.Locator("#ontario").GetByText("from Alta. Reg. 143/2008")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#ontario").GetByText("from O. Reg. 137/15")).ToBeHiddenAsync();
        await Assertions.Expect(page.GetByLabel("Province", new() { Exact = true })).ToHaveValueAsync("Alberta");

        // Five more fill the room once a second educator is in it, and the next is too many for the group.
        var foxes = page.Locator("#rooms .room").Filter(new() { HasText = "Foxes" }).Locator(".pill");
        await Assertions.Expect(foxes).ToHaveTextAsync("Over ratio");
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign Hannah in" }).ClickAsync();
        await Assertions.Expect(warning).ToBeHiddenAsync();
        await Assertions.Expect(foxes).ToHaveTextAsync("Within ratio, room for 5 more");
        await page.GetByRole(AriaRole.Button, new() { Name = "Check a child in" }).ClickAsync(new() { ClickCount = 6 });
        await Assertions.Expect(warning).ToContainTextAsync(GuardSays(AlbertaRules.Pack2021, AlbertaRules.Ratios2021, "Foxes", AgeGroup.DayCare19MonthsTo2Years, children: 13, staff: 3));

        await page.Locator("#ratios").GetByRole(AriaRole.Button, new() { Name = "Ontario" }).ClickAsync();
        await Assertions.Expect(inOntario).ToBeVisibleAsync();
        await Assertions.Expect(chosen).ToHaveTextAsync(["Ontario", "Ontario", "Ontario"]);
        Assert.Empty(scriptErrors);
    }

    /// <summary>
    /// The three screens show what the app does, in the app's words: what the tablet logs comes to the
    /// family's phone by itself and is counted for the director, a nap that ends keeps its line, and a photo
    /// of a child whose family didn't agree to photos stays at the centre.
    /// </summary>
    [Fact]
    public async Task HomePagesThreeScreens_SayWhatTheAppSays()
    {
        var page = await NewPageAsync(new() { TimezoneId = "America/Toronto", ReducedMotion = ReducedMotion.Reduce });
        await page.GotoAsync(WebUrl("/"));
        var (lines, status, note) = (page.Locator("#tl li"), page.Locator("#phs"), page.Locator("#tnote"));
        var (children, entries, latest) = (page.Locator("#vChildren"), page.Locator("#vEntries"), page.Locator("#dlog li"));
        ILocator Button(string name) => page.Locator("#apps").GetByRole(AriaRole.Button, new() { Name = name });
        await Assertions.Expect(status).ToHaveTextAsync("At the centre since 8:05 am");
        await Assertions.Expect(lines).ToHaveTextAsync([$"9:30{AppSays(ReportEntryKind.Meal, MealKind.MorningSnack, "apple slices")}", "8:05Checked in."]);
        await Assertions.Expect(entries).ToHaveTextAsync("212");

        await Button("Nap started").ClickAsync();
        await Assertions.Expect(lines.First).ToHaveTextAsync($"12:11{AppSays(ReportEntryKind.Nap, asleep: new(12, 11))}");
        await Button("Lunch: all eaten").ClickAsync();
        await Assertions.Expect(lines.First).ToHaveTextAsync($"12:14{AppSays(ReportEntryKind.Meal, MealKind.Lunch, "pasta")}");
        await Button("Nap ended").ClickAsync();
        await Assertions.Expect(lines.Nth(1)).ToHaveTextAsync($"12:11{AppSays(ReportEntryKind.Nap, asleep: new(12, 11), awake: new(12, 17))}");
        await Assertions.Expect(lines).ToHaveCountAsync(4);
        await Assertions.Expect(entries).ToHaveTextAsync("214");

        await Button("Check out").ClickAsync();
        await Assertions.Expect(status).ToHaveTextAsync("Left the centre at 12:20 pm");
        await Assertions.Expect(lines.First).ToHaveTextAsync("12:20Checked out.");
        await Assertions.Expect(latest.First).ToHaveTextAsync("12:20Leo M. checked out");
        await Assertions.Expect(children).ToHaveTextAsync("65");
        // The tablet knows who came for Leo; the family's page doesn't say.
        await Assertions.Expect(note).ToHaveTextAsync("Leo went home with Dad. The family and the director have it already.");
        await Assertions.Expect(page.Locator("#tl")).Not.ToContainTextAsync("Dad");

        await Button("Ivy").ClickAsync();
        await Button("Share a photo").ClickAsync();
        await Assertions.Expect(note).ToHaveTextAsync("Photo saved. It isn't shared with families: Ivy has no photo consent.");
        await Button("Maya").ClickAsync();
        await Button("Share a photo").ClickAsync();
        await Assertions.Expect(lines.First).ToHaveTextAsync("12:26Photo");
        await Button("Ivy").ClickAsync();
        await Assertions.Expect(lines).ToHaveTextAsync(["9:45Mood: happy.", "8:40Checked in."]);
    }

    /// <summary>Alberta comes first only for a visitor whose device keeps Alberta's time.</summary>
    [Theory]
    [InlineData("America/Edmonton", "Prairie Sky Calgary")]
    [InlineData("America/Toronto", "Maple Street Childcare")]
    [InlineData("America/Vancouver", "Maple Street Childcare")]
    public async Task HomePageStartsWithTheVisitorsProvince(string timeZone, string centre)
    {
        var page = await NewPageAsync(new() { TimezoneId = timeZone });

        await page.GotoAsync(WebUrl("/"));

        await Assertions.Expect(page.Locator("#ov .ab b:visible")).ToHaveTextAsync(centre);
    }

    [Fact]
    public async Task WebsiteAndStatusPageLinkToEachOther()
    {
        var page = await NewPageAsync();

        await page.GotoAsync(WebUrl("/"));
        await page.GetByRole(AriaRole.Navigation, new() { Name = "Footer" }).GetByRole(AriaRole.Link, new() { Name = "System status" }).ClickAsync();
        await page.WaitForURLAsync("**/status");
        await Assertions.Expect(page.GetByTestId("database-status")).ToHaveTextAsync("Connected");

        // Once Blazor is running it handles links itself, so this one has to load the website's page in full.
        await page.WaitForFunctionAsync("() => window.Blazor !== undefined");
        await page.GetByRole(AriaRole.Link, new() { Name = "\u2190 Alaga home" }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/"));
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Childcare management software, built for Ontario and Alberta.");
    }

    [Fact]
    public async Task StatusPageShowsBuildVersionAndConnectedDatabase()
    {
        var page = await NewPageAsync();

        var response = await page.GotoAsync(WebUrl("/status"));

        Assert.NotNull(response);
        Assert.True(response.Ok, $"Status page returned {response.Status}");
        Assert.Equal("System status · Alaga", await page.TitleAsync());
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "System status" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("build-version")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(@"^0\.1\.0"));
        await Assertions.Expect(page.GetByTestId("api-status")).ToHaveTextAsync("Running");
        await Assertions.Expect(page.GetByTestId("database-status")).ToHaveTextAsync("Connected");
        await Assertions.Expect(page.GetByTestId("start-count")).ToContainTextAsync("Started once since");
        // Milestone 4.5, task 2: the website records each minute it is up from the moment it starts.
        await Assertions.Expect(page.GetByTestId("uptime")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(
            @"^(Not measured yet|\d{1,3}(\.\d{1,2})?% in the last 24 hours, \d{1,3}(\.\d{1,2})?% in the last 30 days)$"));
        await Assertions.Expect(page.GetByTestId("uptime-measured")).ToContainTextAsync("Measured each minute");
    }

    [Fact]
    public async Task StatusPageBecomesInteractiveWithoutErrors()
    {
        var page = await NewPageAsync();
        var consoleErrors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                consoleErrors.Add(message.Text);
            }
        };

        await page.GotoAsync(WebUrl("/status"));
        // Blazor Server connects its circuit after the first render; wait for it to settle.
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.WaitForFunctionAsync("() => window.Blazor !== undefined");

        Assert.Empty(consoleErrors);
        await Assertions.Expect(page.Locator("#blazor-error-ui")).ToBeHiddenAsync();
        await Assertions.Expect(page.GetByTestId("database-status")).ToHaveTextAsync("Connected");
    }

    [Fact]
    public async Task UnknownPageShowsNotFound()
    {
        var page = await NewPageAsync();

        var response = await page.GotoAsync(WebUrl("/no-such-page"));

        Assert.NotNull(response);
        Assert.Equal(404, response.Status);
    }

    // What the app's page says of an entry of the day's report, at the sample centre in Ontario.
    private static string AppSays(ReportEntryKind kind, MealKind? meal = null, string? text = null, TimeOnly? asleep = null, TimeOnly? awake = null)
    {
        static DateTimeOffset? At(TimeOnly? time) => time is { } t ? new DateTimeOffset(new DateOnly(2026, 11, 3), t, TimeSpan.FromHours(-5)).ToUniversalTime() : null;
        var entry = new ReportEntryRecord(Guid.NewGuid(), Guid.NewGuid(), kind, default, default,
            Meal: meal, Eaten: meal is null ? null : AmountEaten.All, Text: text, StartedAtUtc: At(asleep), EndedAtUtc: At(awake));
        return ReportWords.Describe(entry, CentreTime.Zone("America/Toronto"));
    }

    // What the ratio guard finds in a room of two-year-olds at a quarter to ten.
    private static string GuardSays(RulePack pack, IReadOnlyList<RatioRule> rules, string room, AgeGroup ageGroup, int children, int staff) =>
        RatioGuard.Check(
            new RoomNow(room, ageGroup, LicensedCapacity: 15,
                [.. Enumerable.Range(1, children).Select(n => new ChildInRoom($"Child {n}", AgeMonths: 26))],
                [.. Enumerable.Range(1, staff).Select(n => new AdultInRoom($"Educator {n}", AdultKind.Employee))],
                new TimeOnly(9, 45), new ProgramDay(new TimeOnly(7, 0), new TimeOnly(18, 0))),
            GuardRuleBook.ToGuardRules(pack, rules)).Findings.Single(f => f.IsBreach).Text;

    private async Task<IPage> NewPageAsync(BrowserNewContextOptions? options = null)
    {
        // The web app uses the ASP.NET Core development certificate.
        options ??= new();
        options.IgnoreHTTPSErrors = true;
        var context = await browser.NewContextAsync(options);
        return await context.NewPageAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
