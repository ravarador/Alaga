using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// The frame around every signed-in page, in a real browser. On a computer the menu stands beside the
/// page and the person's own links are at the top. On a phone a button that says which part of the app
/// this is opens the menu over the page, and the person's initials open their own links. A parent has
/// few places to go, so those stay in sight.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class MainMenuScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const int Height = 844;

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
    public async Task OnAComputer_TheMenuStandsBesideThePage()
    {
        var page = await SignedInAsync("menu-computer", Role.Director, width: 1280);

        var menu = page.GetByTestId("menu");
        await Assertions.Expect(Item(menu, "Today")).ToBeVisibleAsync();
        await Assertions.Expect(Item(menu, "Audit log")).ToBeVisibleAsync();
        await Assertions.Expect(MenuButton(page)).ToHaveCountAsync(0);
        var beside = await BoxAsync(menu);
        var main = await BoxAsync(page.Locator("main"));
        Assert.True(beside.X + beside.Width <= main.X, $"The menu ends at {beside.X + beside.Width} and the page starts at {main.X}.");

        // Their name and their own links are at the top, with nothing to open first.
        await Assertions.Expect(page.Locator("#account").GetByText("Test menu-computer")).ToBeVisibleAsync();
        await Assertions.Expect(InitialsButton(page, "menu-computer")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("language-choice")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Passkeys" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Sign out" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task OnAPhone_AButtonOpensTheMenu_AndSaysWhereTheyAre()
    {
        var page = await SignedInAsync("menu-phone", Role.Director, width: 390);

        var menu = page.GetByTestId("menu");
        await Assertions.Expect(MenuButton(page)).ToHaveTextAsync("Today");
        await Assertions.Expect(menu).ToBeHiddenAsync();

        // It opens over the page, which stays where it was, and closes once they choose.
        var before = await BoxAsync(page.Locator("main"));
        await MenuButton(page).ClickAsync();
        await Assertions.Expect(Item(menu, "Audit log")).ToBeInViewportAsync();
        Assert.Equal(before.Y, (await BoxAsync(page.Locator("main"))).Y);
        await Item(menu, "Children").ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/children"));
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Children", Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(menu).ToBeHiddenAsync();
        await Assertions.Expect(MenuButton(page)).ToHaveTextAsync("Children");

        // The Escape key closes it too.
        await MenuButton(page).ClickAsync();
        await Assertions.Expect(menu).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(menu).ToBeHiddenAsync();

        // So does a tap beside it, and that is all it does: it doesn't open the child whose card is there. The next tap does.
        // The page is live first: the list is drawn anew as it comes alive, and a tap in that instant lands on nothing.
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await MenuButton(page).ClickAsync();
        var (x, y) = await MiddleOfFirstBelowAsync(page.GetByTestId("child"), await BoxAsync(menu));
        await page.Mouse.ClickAsync(x, y);
        await Assertions.Expect(menu).ToBeHiddenAsync();
        Assert.Equal(WebUrl("/app/children"), await page.EvaluateAsync<string>("() => location.href"));
        await page.Mouse.ClickAsync(x, y);
        // Not WaitForURLAsync: after a tap by place it can look just before the address changes, and then miss the change.
        await Assertions.Expect(page).ToHaveURLAsync(new Regex("/app/children/[0-9a-f-]{36}$"));
    }

    [Fact]
    public async Task OnAPhone_AMenuOpenedBeforeThePageIsLive_StaysOpen()
    {
        var page = await SignedInAsync("menu-waking", Role.Director, width: 390);
        using var answers = await HeldAnswers.ForNextPageAsync(page);
        await page.ReloadAsync();
        await answers.AskedAsync();

        // The page can be seen, and isn't live yet. Their own links are opened and closed again, and then the menu is opened.
        var signOut = page.GetByRole(AriaRole.Button, new() { Name = "Sign out" });
        await InitialsButton(page, "menu-waking").ClickAsync();
        await Assertions.Expect(signOut).ToBeInViewportAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(signOut).ToHaveCountAsync(0);
        var menu = page.GetByTestId("menu");
        await MenuButton(page).ClickAsync();
        await Assertions.Expect(Item(menu, "Children")).ToBeInViewportAsync();
        await Assertions.Expect(page.Locator("main[data-render-mode=waking]")).ToBeVisibleAsync();

        // Coming alive draws the page anew. What was open still is, and nothing else.
        answers.Release();
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(Item(menu, "Children")).ToBeInViewportAsync();
        await Assertions.Expect(signOut).ToHaveCountAsync(0);
        await Item(menu, "Children").ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/children"));
        await Assertions.Expect(menu).ToBeHiddenAsync();
    }

    [Fact]
    public async Task OnAPhone_TheInitialsOpenThePersonsOwnLinks()
    {
        var page = await SignedInAsync("menu-initials", Role.Educator, width: 390);

        await Assertions.Expect(InitialsButton(page, "menu-initials").GetByTestId("avatar-initials")).ToHaveTextAsync("TM");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Sign out" })).ToHaveCountAsync(0);
        await InitialsButton(page, "menu-initials").ClickAsync();
        await Assertions.Expect(page.Locator("#account").GetByText("Test menu-initials")).ToBeInViewportAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Passkeys" }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/account/passkeys"));
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Sign out" })).ToHaveCountAsync(0);
        // A page that isn't in the menu.
        await Assertions.Expect(MenuButton(page)).ToHaveTextAsync("Menu");

        await InitialsButton(page, "menu-initials").ClickAsync();
        await page.GetByTestId("language-choice").ClickAsync();
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr");
        await InitialsButton(page, "menu-initials").ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Se déconnecter" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("signed-out")).ToHaveTextAsync("Vous êtes déconnecté.");
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1280)]
    public async Task AParentsPlaces_StayInSightAboveThePage(int width)
    {
        var page = await SignedInAsync($"menu-parent-{width}", Role.Parent, width);

        var menu = page.GetByTestId("menu");
        await Assertions.Expect(menu.GetByRole(AriaRole.Link)).ToHaveTextAsync(["Today", "My children"]);
        await Item(menu, "My children").ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/family"));
        await Assertions.Expect(Item(menu, "Today")).ToBeInViewportAsync();
        await Assertions.Expect(Item(menu, "My children")).ToBeInViewportAsync();
        await Assertions.Expect(MenuButton(page)).ToHaveCountAsync(0);
        var above = await BoxAsync(menu);
        var main = await BoxAsync(page.Locator("main"));
        Assert.True(above.Y + above.Height <= main.Y, $"The menu ends at {above.Y + above.Height} and the page starts at {main.Y}.");
    }

    private static ILocator Item(ILocator menu, string name) => menu.GetByRole(AriaRole.Link, new() { Name = name, Exact = true });

    /// <summary>The button that opens the menu on a phone, by its place in the menu's landmark: its text says where they are.</summary>
    private static ILocator MenuButton(IPage page) =>
        page.GetByRole(AriaRole.Navigation, new() { NameRegex = new("^(Main menu|Menu principal)$") }).GetByRole(AriaRole.Button);

    /// <summary>The button with their initials, which is read out as their name.</summary>
    private static ILocator InitialsButton(IPage page, string name) =>
        page.GetByRole(AriaRole.Button, new() { Name = $"Test {name}", Exact = true });

    private static async Task<LocatorBoundingBoxResult> BoxAsync(ILocator locator)
    {
        var box = await locator.BoundingBoxAsync();
        Assert.NotNull(box);
        return box;
    }

    /// <summary>The middle of the first of these that stands wholly beneath the open menu, on the part of the page that is in sight.</summary>
    private static async Task<(float X, float Y)> MiddleOfFirstBelowAsync(ILocator items, LocatorBoundingBoxResult menu)
    {
        await Assertions.Expect(items.First).ToBeVisibleAsync();
        foreach (var item in await items.AllAsync())
        {
            var box = await BoxAsync(item);
            if (box.Y > menu.Y + menu.Height && box.Y + box.Height < Height)
            {
                return (box.X + (box.Width / 2), box.Y + (box.Height / 2));
            }
        }
        throw new Xunit.Sdk.XunitException($"Nothing is in sight beneath the menu, which ends at {menu.Y + menu.Height} of {Height}.");
    }

    private async Task<IPage> SignedInAsync(string name, Role role, int width)
    {
        var email = await TestAccounts.CreateAccountAsync(fixture, name, role, DemoData.OrganisationId, DemoData.CentreId);
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = width, Height = Height } });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
