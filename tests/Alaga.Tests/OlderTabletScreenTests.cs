using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// The demo's look on a classroom tablet whose browser was never updated. A browser from before Chrome 105 (August
/// 2022) doesn't know <c>:has()</c>, and one from before Chrome 108 doesn't know <c>dvh</c>. Here a browser of today
/// gets the style files with a made-up name for each, which it passes over as the old one does.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OlderTabletScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    // Space that is meant to be there, in pixels: 1rem, less what rounding takes.
    private const double Gap = 15;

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
    public async Task ItsScreens_FillTheWindow_AndNothingInThemIsOutOfLineOrSqueezed()
    {
        var organisation = await AddCentreAsync();
        var tablet = await OlderBrowserAsync();

        // Signing in: a button as wide as the fields above it.
        await tablet.GotoAsync(WebUrl("/signin"));
        var email = await BoxAsync(tablet.GetByLabel("Email"));
        var password = await BoxAsync(tablet.GetByLabel("Password"));
        var signIn = await BoxAsync(tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }));
        var signInPage = await BoxAsync(tablet.Locator(".plain"));

        // The lock screen: the PIN under the names, in the middle, with the button beneath it.
        await RegisterAsync(tablet, organisation);
        Assert.False(await tablet.EvaluateAsync<bool>(KnowsNewerStyles), "The page still has a style that a browser of 2022 doesn't know.");
        var lockScreen = await BoxAsync(tablet.Locator(".lock"));
        var pin = await BoxAsync(tablet.GetByLabel("Your PIN"));
        var unlock = await BoxAsync(tablet.GetByRole(AriaRole.Button, new() { Name = "Unlock" }));
        // The old browser puts the PIN in the middle only in a grid. Today's does so in any form, so here its place alone shows nothing.
        var lockForm = await tablet.Locator(".lock main form").EvaluateAsync<string>("form => getComputedStyle(form).display");

        // The room: an open child has the whole width of the list, and the fields in it stand apart.
        await UnlockAsync(tablet);
        var room = await BoxAsync(tablet.Locator(".tablet"));
        var child = tablet.GetByTestId("child-row").Filter(new() { HasText = "Ava Tester" });
        var closed = await BoxAsync(child);
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Log an incident for Ava Tester" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("incident-form")).ToBeVisibleAsync();
        var (open, list) = (await BoxAsync(child), await BoxAsync(child.Locator("xpath=..")));
        var fields = await tablet.GetByTestId("incident-form").Locator(".field").EvaluateAllAsync<double[]>(SpaceBetween);

        var window = tablet.ViewportSize!.Height;
        Assert.Multiple(
            () => Assert.Equal(email.Width, signIn.Width, tolerance: 1.0),
            () => Assert.InRange(password.Y - (email.Y + email.Height), Gap, 100),
            () => Assert.InRange(signIn.Y - (password.Y + password.Height), Gap, 100),
            () => Assert.InRange(signInPage.Height, window, double.MaxValue),
            () => Assert.InRange(lockScreen.Height, window, double.MaxValue),
            () => Assert.Equal("grid", lockForm),
            () => Assert.Equal(unlock.X + (unlock.Width / 2), pin.X + (pin.Width / 2), tolerance: 1.0),
            () => Assert.InRange(unlock.Y - (pin.Y + pin.Height), Gap, 100),
            () => Assert.InRange(room.Height, window, double.MaxValue),
            () => Assert.InRange(closed.Width, 1, list.Width / 2),
            () => Assert.Equal(list.Width, open.Width, tolerance: 1.0),
            () => Assert.NotEmpty(fields),
            () => Assert.All(fields, space => Assert.InRange(space, Gap, double.MaxValue)));
    }

    /// <summary>
    /// The Android app's page, src/Alaga.Mobile/wwwroot/index.html. A browser from before Chrome 94 (September 2021) can't
    /// read Blazor's script: here a script that no browser can read stands in for it.
    /// </summary>
    [Theory]
    [InlineData("en-CA", "This tablet's browser is too old for Alaga. Open the Play Store, update Android System WebView and Google Chrome, then close Alaga and open it again.")]
    [InlineData("fr-CA", "Le navigateur de cette tablette est trop ancien pour Alaga. Ouvrez le Play Store, mettez à jour Android System WebView et Google Chrome, puis fermez Alaga et ouvrez-le de nouveau.")]
    public async Task TheAndroidApp_SaysWhatToUpdate_WhenTheBrowserCantReadItsScript(string language, string message)
    {
        var app = await AndroidAppPageAsync(language, "class { no browser reads this");

        await Assertions.Expect(app.GetByTestId("old-browser")).ToHaveTextAsync(message);
        await Assertions.Expect(app.GetByText("Loading...")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task TheAndroidApp_SaysNothingOfIt_WhenTheBrowserReadsItsScript()
    {
        // Blazor's script gives the window this name as it runs, and starts when the app says so.
        var app = await AndroidAppPageAsync("en-CA", "window.Blazor = { start: () => { } };");

        await Assertions.Expect(app.Locator("#app")).ToHaveTextAsync("Loading...");
        await Assertions.Expect(app.GetByTestId("old-browser")).ToHaveCountAsync(0);
    }

    private async Task<IPage> AndroidAppPageAsync(string language, string blazorScript)
    {
        var context = await browser.NewContextAsync(new() { Locale = language, ViewportSize = new() { Width = 800, Height = 1280 } });
        await context.RouteAsync("**/*", route => new Uri(route.Request.Url).AbsolutePath switch
        {
            "/" => route.FulfillAsync(new() { ContentType = "text/html", Path = Path.Combine(RepositoryRoot(), "src", "Alaga.Mobile", "wwwroot", "index.html") }),
            "/_framework/blazor.webview.js" => route.FulfillAsync(new() { ContentType = "text/javascript", Body = blazorScript }),
            _ => route.FulfillAsync(new() { Status = 404 }),
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("https://app.alaga.test/");
        return page;
    }

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Alaga.Server.slnf")))
            {
                return folder.FullName;
            }
        }
        throw new DirectoryNotFoundException("Couldn't find the repository root (Alaga.Server.slnf) above " + AppContext.BaseDirectory);
    }

    /// <summary>The space between each field and the next, from the top of the form to its end.</summary>
    private const string SpaceBetween =
        """
        fields => fields.map(f => f.getBoundingClientRect()).flatMap((box, i, all) => i === 0 ? [] : [box.top - all[i - 1].bottom])
        """;

    /// <summary>Whether a style the browser took in, also from a file that another one brings in, uses what a browser of 2022 doesn't know.</summary>
    private const string KnowsNewerStyles =
        """
        () => {
            const text = sheet => [...sheet.cssRules].map(rule => rule.styleSheet ? text(rule.styleSheet) : rule.cssText).join("\n");
            return /:has\(|dvh/.test([...document.styleSheets].map(text).join("\n"));
        }
        """;

    /// <summary>A page of a tablet held on its side, whose browser passes over <c>:has()</c> and <c>dvh</c>.</summary>
    private async Task<IPage> OlderBrowserAsync()
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1280, Height = 800 } });
        await PassOverNewerStylesAsync(context);
        return await context.NewPageAsync();
    }

    /// <summary>Also for the tests of other screens that an older tablet shows.</summary>
    internal static Task PassOverNewerStylesAsync(IBrowserContext context) =>
        context.RouteAsync(url => new Uri(url).AbsolutePath.EndsWith(".css", StringComparison.Ordinal), async route =>
        {
            var styles = await (await route.FetchAsync()).TextAsync();
            await route.FulfillAsync(new()
            {
                ContentType = "text/css; charset=utf-8",
                Body = styles.Replace(":has(", ":unknown-has(", StringComparison.Ordinal).Replace("dvh", "unknownvh", StringComparison.Ordinal),
            });
        });

    private async Task RegisterAsync(IPage page, TestOrganisation organisation)
    {
        await page.GetByLabel("Email").FillAsync(organisation.OwnerEmail);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));

        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Staff member").SelectOptionAsync(new SelectOptionValue { Label = $"Grace Mensah ({organisation.CentreName})" });
        await page.GetByLabel("New PIN").FillAsync("2468");
        await page.GetByLabel("The same PIN again").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Set PIN" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("tablets-status")).ToHaveTextAsync("PIN set.");
        await page.GetByLabel("Tablet name").FillAsync("Busy Bees tablet");
        await page.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));
    }

    private static async Task UnlockAsync(IPage page)
    {
        await page.GetByLabel("Grace Mensah").CheckAsync();
        await page.GetByLabel("Your PIN").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet/home"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
    }

    /// <summary>A centre with one room, one educator, and three children, of whom Ava is here.</summary>
    private async Task<TestOrganisation> AddCentreAsync()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Oldertablet");
        var now = DateTimeOffset.UtcNow;
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
        };
        var children = new[] { "Ava", "Ben", "Cleo" }.Select(first => new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id, FirstName = first,
            LastName = "Tester", DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-20)), CreatedAtUtc = now,
        }).ToList();
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Add(room);
        db.AddRange(children);
        db.AddRange(
            new StaffMember
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = "Grace Mensah",
                Kind = StaffKind.Employee, CreatedAtUtc = now,
            },
            new AttendanceEvent
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Kind = AttendanceKind.ChildCheckedIn,
                ChildId = children[0].Id, RoomId = room.Id, OccurredAtUtc = RecentTimes.MinutesAgo(60), ReceivedAtUtc = now,
            });
        await db.SaveChangesAsync();
        return organisation;
    }

    private static async Task<LocatorBoundingBoxResult> BoxAsync(ILocator locator)
    {
        var box = await locator.BoundingBoxAsync();
        Assert.NotNull(box);
        return box;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
