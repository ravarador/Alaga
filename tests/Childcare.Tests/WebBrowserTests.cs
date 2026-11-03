using Microsoft.Playwright;

namespace Childcare.Tests;

/// <summary>Opens the web app in Chromium and checks what a person sees on the landing and status pages.</summary>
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
    public async Task LandingPageShowsProductAndLinksToStatus()
    {
        var page = await NewPageAsync();

        var response = await page.GotoAsync(WebUrl("/"));

        Assert.NotNull(response);
        Assert.True(response.Ok, $"Landing page returned {response.Status}");
        Assert.StartsWith("Childcare Platform", await page.TitleAsync());
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Run your whole centre from one calm, reliable app.");
        await Assertions.Expect(page.GetByTestId("build-version")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(@"^0\.1\.0"));

        await page.WaitForFunctionAsync("() => window.Blazor !== undefined");
        await page.GetByRole(AriaRole.Navigation, new() { Name = "Main" }).GetByRole(AriaRole.Link, new() { Name = "System status" }).ClickAsync();
        await page.WaitForURLAsync("**/status");
        await Assertions.Expect(page.GetByTestId("database-status")).ToHaveTextAsync("Connected");
    }

    [Fact]
    public async Task StatusPageShowsBuildVersionAndConnectedDatabase()
    {
        var page = await NewPageAsync();

        var response = await page.GotoAsync(WebUrl("/status"));

        Assert.NotNull(response);
        Assert.True(response.Ok, $"Status page returned {response.Status}");
        Assert.Equal("System status · Childcare Platform", await page.TitleAsync());
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "System status" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("build-version")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(@"^0\.1\.0"));
        await Assertions.Expect(page.GetByTestId("api-status")).ToHaveTextAsync("Running");
        await Assertions.Expect(page.GetByTestId("database-status")).ToHaveTextAsync("Connected");
        await Assertions.Expect(page.GetByTestId("start-count")).ToContainTextAsync("Started once since");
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
