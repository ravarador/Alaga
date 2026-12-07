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
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Childcare management software, built for Ontario centres.");

        var nav = page.GetByRole(AriaRole.Navigation, new() { Name = "Main" });
        await nav.GetByRole(AriaRole.Link, new() { Name = "A day in the app" }).ClickAsync();
        await page.WaitForURLAsync("**/day");
        await Assertions.Expect(page.Locator("header nav a[aria-current=page]")).ToHaveTextAsync("A day in the app");

        await nav.GetByRole(AriaRole.Link, new() { Name = "Product" }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/"));
        Assert.Empty(scriptErrors);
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
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Childcare management software, built for Ontario centres.");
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

    private async Task<IPage> NewPageAsync()
    {
        // The web app uses the ASP.NET Core development certificate.
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        return await context.NewPageAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
