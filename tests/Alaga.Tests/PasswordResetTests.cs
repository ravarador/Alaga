using System.Net.Http.Json;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 0.2, task 7a: someone who forgot their password gets a link by email, chooses a new
/// password with it, and the link then stops working. In development, emails go to /dev/outbox.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class PasswordResetTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string SentMessage =
        "If an account uses that email, we've sent it a link to choose a new password. The link works for 3 hours.";
    private const string ExpiredMessage =
        "This link has expired or has already been used. Ask for a new one from the sign-in page.";
    private const string NewPassword = "Brand-New-Pass-42";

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
    public async Task ForgottenPassword_IsResetWithTheEmailedLink_Once()
    {
        var email = await TestAccounts.CreateEducatorAsync(fixture, "reset");
        var page = await NewPageAsync();

        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByRole(AriaRole.Link, new() { Name = "Forgot your password?" }).ClickAsync();
        // The link is followed by Blazor's enhanced navigation, which changes the address before
        // it puts the new page in place. The sign-in page has an Email field too, so wait for the
        // new page's heading: filling earlier types into a field that is then replaced.
        await page.WaitForURLAsync(WebUrl("/forgot-password"));
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Reset your password" })).ToBeVisibleAsync();
        await AskForLinkAsync(page, email);

        var link = await LinkSentToAsync(email);
        await ChooseNewPasswordAsync(page, link);
        await Assertions.Expect(page.GetByTestId("reset-done")).ToContainTextAsync("Your password is changed.");

        // The new password signs in; the old one doesn't.
        await SignInAsync(page, email, DemoData.Password);
        await Assertions.Expect(page.GetByTestId("signin-error")).ToBeVisibleAsync();
        await SignInAsync(page, email, NewPassword);
        await page.WaitForURLAsync(WebUrl("/app"));

        // The same link can't be used a second time.
        var second = await NewPageAsync();
        await ChooseNewPasswordAsync(second, link, "Another-New-Pass-43");
        await Assertions.Expect(second.GetByTestId("reset-error")).ToHaveTextAsync(ExpiredMessage);
    }

    [Fact]
    public async Task UnknownEmail_GetsTheSameAnswer_AndNoEmail()
    {
        var email = $"nobody-{Guid.NewGuid():N}@test.alaga.test";
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl("/forgot-password"));

        await AskForLinkAsync(page, email);

        Assert.DoesNotContain(await OutboxAsync(), m => m.To == email);
    }

    [Fact]
    public async Task ResettingThePassword_EndsALockout()
    {
        var email = await TestAccounts.CreateEducatorAsync(fixture, "reset-lockout");
        await TestAccounts.WithUserAsync(fixture, email, (users, user) => users.SetLockoutEndDateAsync(user, DateTimeOffset.UtcNow.AddMinutes(15)));
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl("/forgot-password"));
        await AskForLinkAsync(page, email);

        await ChooseNewPasswordAsync(page, await LinkSentToAsync(email));
        await Assertions.Expect(page.GetByTestId("reset-done")).ToBeVisibleAsync();

        await SignInAsync(page, email, NewPassword);
        await page.WaitForURLAsync(WebUrl("/app"));
    }

    [Theory]
    [InlineData("/reset-password")]
    [InlineData("/reset-password?email=someone%40test.alaga.test")]
    public async Task IncompleteLink_SaysSo(string address)
    {
        var page = await NewPageAsync();

        await page.GotoAsync(WebUrl(address));

        await Assertions.Expect(page.GetByTestId("reset-error")).ToContainTextAsync("This link isn't complete.");
    }

    [Fact]
    public async Task GarbledCode_IsTreatedAsExpired()
    {
        var email = await TestAccounts.CreateEducatorAsync(fixture, "garbled");
        var page = await NewPageAsync();

        await ChooseNewPasswordAsync(page, WebUrl($"/reset-password?email={Uri.EscapeDataString(email)}&code=bm90LWEtdG9rZW4"));

        await Assertions.Expect(page.GetByTestId("reset-error")).ToHaveTextAsync(ExpiredMessage);
    }

    [Fact]
    public async Task Outbox_PageOpensInDevelopment()
    {
        using var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") };

        using var response = await http.GetAsync("/dev/outbox");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Development outbox", await response.Content.ReadAsStringAsync());
    }

    private static async Task AskForLinkAsync(IPage page, string email)
    {
        await page.GetByLabel("Email").FillAsync(email);
        await Assertions.Expect(page.GetByLabel("Email")).ToHaveValueAsync(email);
        await page.GetByRole(AriaRole.Button, new() { Name = "Send the link" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("reset-sent")).ToHaveTextAsync(SentMessage);
    }

    private static async Task ChooseNewPasswordAsync(IPage page, string link, string password = NewPassword)
    {
        await page.GotoAsync(link);
        await page.GetByLabel("New password").FillAsync(password);
        await page.GetByLabel("Type it again").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Change password" }).ClickAsync();
    }

    private async Task SignInAsync(IPage page, string email, string password)
    {
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
    }

    private async Task<string> LinkSentToAsync(string email)
    {
        var message = Assert.Single(await OutboxAsync(), m => m.To == email);
        Assert.Equal("Reset your Alaga password", message.Subject);
        Assert.NotNull(message.Link);
        // The link points at the address the request came in on, so it opens in this test's browser.
        Assert.StartsWith(WebUrl("/reset-password?"), message.Link);
        return message.Link;
    }

    private async Task<List<OutboxMessage>> OutboxAsync()
    {
        using var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        return await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
    }

    private sealed record OutboxMessage(string To, string Subject, string Body, string? Link);

    private async Task<IPage> NewPageAsync()
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        return await context.NewPageAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
