using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 0.2, task 8: a signed-in person adds a passkey, signs in with it instead of a
/// password, and can remove it. Chromium's virtual authenticator (DevTools WebAuthn domain)
/// stands in for Windows Hello or a phone, so a real device still needs a hand check.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class PasskeyTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task AddedPasskey_SignsIn_WithoutAPassword_AndCanBeRemoved()
    {
        var email = await TestAccounts.CreateEducatorAsync(fixture, "passkey");
        var page = await NewPageWithAuthenticatorAsync();

        await SignInWithPasswordAsync(page, email);
        await page.GetByRole(AriaRole.Link, new() { Name = "Passkeys" }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/account/passkeys"));
        await Assertions.Expect(page.GetByTestId("no-passkeys")).ToBeVisibleAsync();

        await page.GetByLabel("Name it, so you can tell it apart later").FillAsync("Test laptop");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a passkey" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("passkey-status")).ToContainTextAsync("Passkey added.");
        await Assertions.Expect(page.GetByTestId("passkeys")).ToContainTextAsync("Test laptop");

        // Sign out, then sign back in with the passkey alone: no email, no password.
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
        await page.WaitForURLAsync(url => url.Contains("/signin"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in with a passkey" }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
        await Assertions.Expect(page.GetByTestId("menu")).ToBeVisibleAsync();

        // Removing it leaves the password as the only way in.
        await page.GotoAsync(WebUrl("/app/account/passkeys"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("passkey-status")).ToHaveTextAsync("Passkey removed.");
        await Assertions.Expect(page.GetByTestId("no-passkeys")).ToBeVisibleAsync();
        Assert.Empty(await TestAccounts.WithUserAsync(fixture, email, (users, user) => users.GetPasskeysAsync(user)));
    }

    [Fact]
    public async Task PasskeyOfARemovedEntry_NoLongerSignsIn()
    {
        var email = await TestAccounts.CreateEducatorAsync(fixture, "passkey-removed");
        var page = await NewPageWithAuthenticatorAsync();
        await SignInWithPasswordAsync(page, email);
        await page.GotoAsync(WebUrl("/app/account/passkeys"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a passkey" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("passkeys")).ToContainTextAsync("Unnamed passkey");
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("no-passkeys")).ToBeVisibleAsync();

        // The authenticator still holds the credential, but the site no longer knows it.
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
        await page.WaitForURLAsync(url => url.Contains("/signin"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in with a passkey" }).ClickAsync();

        await Assertions.Expect(page.GetByTestId("signin-error"))
            .ToHaveTextAsync("That passkey isn't linked to an account here. Sign in with your password instead.");
    }

    [Fact]
    public async Task PasskeysPage_NeedsSignIn()
    {
        var page = await NewPageAsync();

        await page.GotoAsync(WebUrl("/app/account/passkeys"));

        await page.WaitForURLAsync(url => url.Contains("/signin"));
    }

    [Fact]
    public async Task CreationOptions_NeedSignIn()
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = fixture.App.GetEndpoint("web", "https"),
        };

        using var response = await http.PostAsync("/passkeys/creation-options", content: null);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    private async Task SignInWithPasswordAsync(IPage page, string email)
    {
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
    }

    /// <summary>
    /// A page with a virtual platform authenticator that holds discoverable credentials and
    /// verifies the user, like Windows Hello. See the Chrome DevTools Protocol WebAuthn domain.
    /// </summary>
    private async Task<IPage> NewPageWithAuthenticatorAsync()
    {
        var page = await NewPageAsync();
        // A real browser offers a saved passkey in the email field's autofill and waits for the
        // person to pick it; the virtual authenticator would pick it at once, on every load. So
        // these tests turn autofill off and press "Sign in with a passkey" instead.
        await page.AddInitScriptAsync("PublicKeyCredential.isConditionalMediationAvailable = async () => false;");
        var devTools = await page.Context.NewCDPSessionAsync(page);
        await devTools.SendAsync("WebAuthn.enable");
        await devTools.SendAsync("WebAuthn.addVirtualAuthenticator", new Dictionary<string, object>
        {
            ["options"] = new Dictionary<string, object>
            {
                ["protocol"] = "ctap2",
                ["transport"] = "internal",
                ["hasResidentKey"] = true,
                ["hasUserVerification"] = true,
                ["isUserVerified"] = true,
                ["automaticPresenceSimulation"] = true,
            },
        });
        return page;
    }

    private async Task<IPage> NewPageAsync()
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        return await context.NewPageAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
