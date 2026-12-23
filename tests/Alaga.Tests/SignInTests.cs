using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 0.2, task 3: each test login can sign in with its password and sign out again,
/// a wrong password is refused, and signed-out visitors are sent to the sign-in page.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class SignInTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task AppHome_WhenSignedOut_RedirectsToSignIn()
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = fixture.App.GetEndpoint("web", "https"),
        };

        using var response = await http.GetAsync("/app");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/signin?ReturnUrl=%2Fapp", response.Headers.Location?.PathAndQuery);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/day")]
    [InlineData("/status")]
    [InlineData("/signin")]
    public async Task PublicPages_OpenWithoutSigningIn(string address)
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = fixture.App.GetEndpoint("web", "https"),
        };

        using var response = await http.GetAsync(address);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("owner@demo.alaga.test", "Demo Owner")]
    [InlineData("director@demo.alaga.test", "Demo Director")]
    [InlineData("educator@demo.alaga.test", "Demo Educator")]
    [InlineData("billing@demo.alaga.test", "Demo Billing Admin")]
    public async Task TestLogin_SignsInAndOut(string email, string displayName)
    {
        var page = await NewPageAsync();

        // Asking for the app while signed out lands on sign-in, which then returns to the app.
        await page.GotoAsync(WebUrl("/app"));
        await page.WaitForURLAsync("**/signin?ReturnUrl=%2Fapp");
        await SignInAsync(page, email, DemoData.Password);

        await page.WaitForURLAsync(WebUrl("/app"));
        await Assertions.Expect(page.GetByTestId("display-name")).ToHaveTextAsync(displayName);
        await Assertions.Expect(page.GetByTestId("signed-in-email")).ToHaveTextAsync(email);

        await SignOutAsync(page);
    }

    /// <summary>A parent has no menu: signing in takes them to their own children, at their own centre.</summary>
    [Fact]
    public async Task TheParentLogin_SignsInToTheirChildren_AndOut()
    {
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl("/app"));
        await page.WaitForURLAsync("**/signin?ReturnUrl=%2Fapp");
        await SignInAsync(page, "parent@demo.alaga.test", DemoData.Password);

        await page.WaitForURLAsync(WebUrl("/app/family"));
        await Assertions.Expect(page.Locator("#account")).ToContainTextAsync("Demo Parent");
        await Assertions.Expect(page.GetByTestId("menu")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("organisation-name")).ToHaveTextAsync(DemoData.OrganisationName);
        await Assertions.Expect(page.GetByTestId("family-child")).ToContainTextAsync(DemoData.CentreName);
        await Assertions.Expect(page.Locator("main")).Not.ToContainTextAsync(DemoData.SecondCentreName);

        await SignOutAsync(page);
    }

    /// <summary>
    /// Milestone 0.2, task 4: after sign-in the app works in the person's own organisation, and
    /// its database reads see only that organisation's centres, on the first page load and once
    /// the page is interactive.
    /// </summary>
    [Theory]
    [InlineData("director@demo.alaga.test", DemoData.OrganisationName, DemoData.CentreName, DemoData.SecondCentreName)]
    [InlineData("educator@demo.alaga.test", DemoData.OrganisationName, DemoData.CentreName, DemoData.SecondCentreName)]
    [InlineData("owner@maple.alaga.test", DemoData.SecondOrganisationName, DemoData.SecondCentreName, DemoData.CentreName)]
    public async Task SignedIn_SeesOnlyTheirOwnOrganisation(string email, string organisation, string ownCentre, string otherCentre)
    {
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await SignInAsync(page, email, DemoData.Password);
        await page.WaitForURLAsync(WebUrl("/app"));

        // Wait for the interactive render, which reads the database again through the page's circuit.
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("organisation-name")).ToHaveTextAsync(organisation);
        var centres = page.GetByTestId("centres");
        await Assertions.Expect(centres).ToContainTextAsync(ownCentre);
        await Assertions.Expect(centres).Not.ToContainTextAsync(otherCentre);

        // The first render of a full page load runs in the request's own scope, before the circuit.
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByTestId("organisation-name")).ToHaveTextAsync(organisation);
        await Assertions.Expect(page.GetByTestId("centres")).Not.ToContainTextAsync(otherCentre);
    }

    /// <summary>Milestone 0.2, task 5: each test login sees a different menu.</summary>
    [Theory]
    [InlineData("owner@demo.alaga.test", "Today|Centres|Attendance|Rooms|Children|Observations|Planner|Calendar|Outings|Staff|Schedule|Safety|Inspection|Tablets|Menus|Daily reports|Announcements|Concerns|Enrollment|Documents|Billing|People|Organisation|Audit log")]
    [InlineData("director@demo.alaga.test", "Today|Attendance|Rooms|Children|Observations|Planner|Calendar|Outings|Staff|Schedule|Safety|Inspection|Tablets|Menus|Daily reports|Announcements|Concerns|Enrollment|Documents|Billing|People|Audit log")]
    [InlineData("educator@demo.alaga.test", "Today|Rooms|Children|Observations|Planner")]
    [InlineData("billing@demo.alaga.test", "Today|Billing")]
    public async Task TestLogin_SeesItsOwnMenu(string email, string menu)
    {
        var page = await SignedInPageAsync(email);

        var links = page.GetByTestId("menu").GetByRole(AriaRole.Link);

        await Assertions.Expect(links).ToHaveTextAsync(menu.Split('|'));
    }

    /// <summary>
    /// Milestone 0.2 checklist: "As billing admin, paste a child's page address; you get 'not
    /// allowed'". The same holds for any page a role's menu leaves out.
    /// </summary>
    [Theory]
    [InlineData("billing@demo.alaga.test", "/app/children/5d1e3c4a-0000-4000-8000-000000000001")]
    [InlineData("billing@demo.alaga.test", "/app/rooms")]
    [InlineData("educator@demo.alaga.test", "/app/billing")]
    [InlineData("parent@demo.alaga.test", "/app/audit")]
    [InlineData("director@demo.alaga.test", "/app/organisation")]
    [InlineData("educator@demo.alaga.test", "/app/people")]
    [InlineData("educator@demo.alaga.test", "/app/staff")]
    [InlineData("educator@demo.alaga.test", "/app/announcements")]
    [InlineData("billing@demo.alaga.test", "/app/staff")]
    [InlineData("billing@demo.alaga.test", "/app/attendance")]
    [InlineData("parent@demo.alaga.test", "/app/attendance")]
    public async Task PageOutsideTheMenu_IsNotAllowed(string email, string address)
    {
        var page = await SignedInPageAsync(email);

        await page.GotoAsync(WebUrl(address));

        await page.WaitForURLAsync($"**/app/not-allowed?ReturnUrl={Uri.EscapeDataString(address)}");
        await Assertions.Expect(page.GetByTestId("not-allowed")).ToHaveTextAsync("Not allowed");
        await Assertions.Expect(page.GetByTestId("coming-later")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task PageOutsideTheMenu_ReachedInsideTheApp_IsNotAllowed()
    {
        var page = await SignedInPageAsync("billing@demo.alaga.test");
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();

        // Navigating inside the running app goes through its router, not a new page load.
        await page.EvaluateAsync("() => Blazor.navigateTo('/app/children/5d1e3c4a-0000-4000-8000-000000000001')");

        await Assertions.Expect(page.GetByTestId("not-allowed")).ToHaveTextAsync("Not allowed");
        await Assertions.Expect(page.GetByTestId("coming-later")).ToHaveCountAsync(0);

        await page.GetByRole(AriaRole.Link, new() { Name = "Back to Today" }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
    }

    [Theory]
    [InlineData("owner@demo.alaga.test", "/app/organisation")]
    [InlineData("educator@demo.alaga.test", "/app/children/5d1e3c4a-0000-4000-8000-000000000001")]
    [InlineData("billing@demo.alaga.test", "/app/billing")]
    public async Task PageInTheMenu_Opens(string email, string address)
    {
        var page = await SignedInPageAsync(email);

        await page.GotoAsync(WebUrl(address));

        // The page's own heading, whether it is built yet or still says "coming later".
        await Assertions.Expect(page.Locator("main h1")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("not-allowed")).ToHaveCountAsync(0);
        Assert.Equal(WebUrl(address), page.Url);
    }

    private async Task<IPage> SignedInPageAsync(string email)
    {
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await SignInAsync(page, email, DemoData.Password);
        await page.WaitForLandingAsync();
        return page;
    }

    [Theory]
    [InlineData("director@demo.alaga.test", "not-the-password")]
    [InlineData("nobody@demo.alaga.test", DemoData.Password)]
    public async Task WrongEmailOrPassword_IsRefused(string email, string password)
    {
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));

        await SignInAsync(page, email, password);

        await Assertions.Expect(page.GetByTestId("signin-error")).ToHaveTextAsync("That email and password don't match an account.");
        Assert.EndsWith("/signin", new Uri(page.Url).AbsolutePath);
        await page.GotoAsync(WebUrl("/app"));
        await page.WaitForURLAsync("**/signin?ReturnUrl=%2Fapp");
    }

    /// <summary>
    /// Milestone 0.2, task 6: five wrong passwords lock the account for 15 minutes, even against
    /// the right password, and it unlocks by itself once the time has passed.
    /// </summary>
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    private const string LockedOutMessage =
        "Too many wrong passwords. For your security, this account can't sign in for 15 minutes. Try again after that.";

    [Fact]
    public async Task FiveWrongPasswords_LockTheAccountForAWhile()
    {
        var email = await TestAccounts.CreateEducatorAsync(fixture, "lockout");
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));

        for (var attempt = 1; attempt < MaxFailedAttempts; attempt++)
        {
            await SignInAsync(page, email, "not-the-password");
            await Assertions.Expect(page.GetByTestId("signin-error")).ToHaveTextAsync("That email and password don't match an account.");
        }

        await SignInAsync(page, email, "not-the-password");
        await Assertions.Expect(page.GetByTestId("signin-error")).ToHaveTextAsync(LockedOutMessage);

        // While locked, even the right password is refused.
        await SignInAsync(page, email, DemoData.Password);
        await Assertions.Expect(page.GetByTestId("signin-error")).ToHaveTextAsync(LockedOutMessage);

        var lockoutEnd = await TestAccounts.WithUserAsync(fixture, email, (users, user) => users.GetLockoutEndDateAsync(user));
        Assert.NotNull(lockoutEnd);
        var expectedEnd = DateTimeOffset.UtcNow + LockoutDuration;
        Assert.InRange(lockoutEnd.Value, expectedEnd - TimeSpan.FromMinutes(2), expectedEnd + TimeSpan.FromMinutes(1));

        // Fifteen minutes later: move the lockout's end into the past instead of waiting.
        await TestAccounts.WithUserAsync(fixture, email, (users, user) => users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddSeconds(-1)));
        await SignInAsync(page, email, DemoData.Password);
        await page.WaitForURLAsync(WebUrl("/app"));
    }

    [Fact]
    public async Task ARightPassword_ResetsTheCountOfWrongOnes()
    {
        var email = await TestAccounts.CreateEducatorAsync(fixture, "count-reset");
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        for (var attempt = 1; attempt < MaxFailedAttempts; attempt++)
        {
            await SignInAsync(page, email, "not-the-password");
            await Assertions.Expect(page.GetByTestId("signin-error")).ToBeVisibleAsync();
        }

        await SignInAsync(page, email, DemoData.Password);
        await page.WaitForURLAsync(WebUrl("/app"));

        var failures = await TestAccounts.WithUserAsync(fixture, email, (users, user) => users.GetAccessFailedCountAsync(user));
        Assert.Equal(0, failures);
    }

    [Fact]
    public async Task EmptyForm_SaysWhatIsMissing()
    {
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));

        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();

        await Assertions.Expect(page.GetByText("Enter your email.")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Enter your password.")).ToBeVisibleAsync();
    }

    private static async Task SignInAsync(IPage page, string email, string password)
    {
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
    }

    /// <summary>Signs out, and then the app asks for a sign-in again.</summary>
    private async Task SignOutAsync(IPage page)
    {
        // Signing out works from the interactive page, once Blazor is running.
        await page.WaitForFunctionAsync("() => window.Blazor !== undefined");
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
        await page.WaitForURLAsync("**/signin?signedOut=true");
        await Assertions.Expect(page.GetByTestId("signed-out")).ToHaveTextAsync("You're signed out.");

        await page.GotoAsync(WebUrl("/app"));
        await page.WaitForURLAsync("**/signin?ReturnUrl=%2Fapp");
    }

    private async Task<IPage> NewPageAsync()
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        return await context.NewPageAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
