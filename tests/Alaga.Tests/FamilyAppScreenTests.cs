using System.Text.Json;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.5, task 4, in a real browser with the demo data: the family pages can be added to a
/// phone's home screen. Chromium reads the manifest without errors, with what an install needs; the
/// icons it names are there at their sizes; the app opens at sign-in when signed out, then at My
/// children for a parent and at Today for staff. The classroom tablet's pages don't offer it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class FamilyAppScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private IPlaywright playwright = null!;
    private IBrowser browser = null!;

    public async Task InitializeAsync()
    {
        var exitCode = Microsoft.Playwright.Program.Main(["install", "chromium"]);
        Assert.Equal(0, exitCode);
        playwright = await Playwright.CreateAsync();
        browser = await playwright.Chromium.LaunchAsync(new() { Args = ["--no-proxy-server"] });
    }

    public async Task DisposeAsync()
    {
        await browser.DisposeAsync();
        playwright.Dispose();
    }

    [Fact]
    public async Task TheSignInPage_OffersAnInstallableApp_WithItsIcons()
    {
        var page = await (await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true })).NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await Assertions.Expect(page.Locator("link[rel=manifest]")).ToHaveAttributeAsync("href", "app.webmanifest");
        await Assertions.Expect(page.Locator("link[rel=apple-touch-icon]")).ToHaveAttributeAsync("href", "icons/apple-touch-icon.png");

        // Chromium's own reading of the manifest (DevTools protocol): no errors, and what a Chromium
        // browser needs to install it (MDN, "Making PWAs installable"): a name, a 192px and a 512px
        // icon, a start URL and a display mode. (Headless Chromium's Page.getInstallabilityErrors
        // reports nothing even for a manifest with no icons, so it isn't used.)
        var cdp = await page.Context.NewCDPSessionAsync(page);
        var read = (await cdp.SendAsync("Page.getAppManifest"))!.Value;
        Assert.EndsWith("/app.webmanifest", read.GetProperty("url").GetString(), StringComparison.Ordinal);
        Assert.Empty(read.GetProperty("errors").EnumerateArray());
        var parsed = read.GetProperty("manifest");
        Assert.Equal("Alaga", parsed.GetProperty("name").GetString());
        // Chromium names the display mode by its own enum: "kStandalone".
        Assert.Equal("standalone", parsed.GetProperty("display").GetString()!.TrimStart('k'), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(WebUrl("/app/start"), parsed.GetProperty("startUrl").GetString());
        var parsedSizes = parsed.GetProperty("icons").EnumerateArray().Select(i => i.GetProperty("sizes").GetString()).ToList();
        Assert.Contains("192x192", parsedSizes);
        Assert.Contains("512x512", parsedSizes);

        // The manifest itself.
        var response = await page.Context.APIRequest.GetAsync(WebUrl("/app.webmanifest"));
        Assert.Equal(200, response.Status);
        Assert.StartsWith("application/manifest+json", response.Headers["content-type"], StringComparison.Ordinal);
        var json = JsonDocument.Parse(await response.TextAsync()).RootElement;
        Assert.Equal("Alaga", json.GetProperty("name").GetString());
        Assert.Equal("/app/start", json.GetProperty("start_url").GetString());
        Assert.Equal("standalone", json.GetProperty("display").GetString());

        // Each icon is a PNG of the size the manifest gives, and so is the iPhone's.
        var icons = json.GetProperty("icons").EnumerateArray()
            .Select(i => (Src: i.GetProperty("src").GetString()!, Sizes: i.GetProperty("sizes").GetString()!))
            .Append((Src: "/icons/apple-touch-icon.png", Sizes: "180x180"))
            .ToList();
        Assert.Contains(icons, i => i.Sizes == "192x192");
        Assert.Contains(icons, i => i.Sizes == "512x512");
        foreach (var (src, sizes) in icons)
        {
            var icon = await page.Context.APIRequest.GetAsync(WebUrl(src));
            Assert.Equal(200, icon.Status);
            Assert.Equal("image/png", icon.Headers["content-type"]);
            var size = PngSize(await icon.BodyAsync());
            Assert.Equal(sizes, $"{size.Width}x{size.Height}");
        }

    }

    [Fact]
    public async Task TheApp_OpensAtSignIn_ThenAtMyChildrenForAParent_AndTodayForStaff()
    {
        var parent = await (await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true })).NewPageAsync();
        await parent.GotoAsync(WebUrl("/app/start"));
        await parent.WaitForURLAsync(url => url.Contains("/signin?ReturnUrl=%2Fapp%2Fstart", StringComparison.Ordinal));
        await parent.GetByLabel("Email").FillAsync("parent@demo.alaga.test");
        await parent.GetByLabel("Password").FillAsync(DemoData.Password);
        await parent.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await parent.WaitForURLAsync(WebUrl("/app/family"));
        await Assertions.Expect(parent.GetByTestId("family-child")).Not.ToHaveCountAsync(0);
        // Opened again, signed in: straight to My children.
        await parent.GotoAsync(WebUrl("/app/start"));
        await parent.WaitForURLAsync(WebUrl("/app/family"));
        await Assertions.Expect(parent.Locator("link[rel=manifest]")).ToHaveCountAsync(1);

        var director = await (await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true })).NewPageAsync();
        await director.GotoAsync(WebUrl("/signin"));
        await director.GetByLabel("Email").FillAsync("director@demo.alaga.test");
        await director.GetByLabel("Password").FillAsync(DemoData.Password);
        await director.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await director.WaitForURLAsync(WebUrl("/app"));
        await director.GotoAsync(WebUrl("/app/start"));
        await director.WaitForURLAsync(WebUrl("/app"));

        // The tablet's lock screen doesn't offer the family app.
        await director.GotoAsync(WebUrl("/tablet"));
        await Assertions.Expect(director.Locator("link[rel=manifest]")).ToHaveCountAsync(0);
        await Assertions.Expect(director.Locator("link[rel=icon]")).ToHaveCountAsync(1);
    }

    /// <summary>A PNG's width and height, from its header.</summary>
    private static (int Width, int Height) PngSize(byte[] png)
    {
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], png[..4]);
        static int BigEndian(byte[] b, int at) => (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];
        return (BigEndian(png, 16), BigEndian(png, 20));
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
