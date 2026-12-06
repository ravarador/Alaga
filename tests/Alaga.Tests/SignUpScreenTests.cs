using System.Net.Http.Json;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.1, task 1, in a real browser: someone signed out creates an organisation from the
/// sign-in page, is told what is missing, gets the emailed link, chooses a password and lands in
/// their new organisation's setup wizard; the link then works no more. Someone
/// whose email already has an account signs in from the link and the organisation is added to it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class SignUpScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string Password = "Sign-Up-Test-2026";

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
    public async Task SomeoneSignsUp_ChoosesAPassword_AndLandsInTheirNewOrganisation()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = $"Maple Grove {suffix}";
        var email = $"owner-{suffix}@signup.example";
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();

        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByTestId("sign-up-link").ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Create your organisation" })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Email me the link" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("sign-up-problems")).ToContainTextAsync("Enter your organisation's name.");

        await page.GetByLabel("Organisation name").FillAsync(organisation);
        await page.GetByLabel("Your name").FillAsync("Priya Shah");
        await page.GetByLabel("Your email").FillAsync(email);
        await page.GetByRole(AriaRole.Button, new() { Name = "Email me the link" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("sign-up-sent")).ToContainTextAsync("Check your email.");

        var link = await LinkAsync(email);
        await page.GotoAsync(link);
        await Assertions.Expect(page.GetByTestId("sign-up-organisation")).ToHaveTextAsync($"{organisation}, with {email} as its owner.");
        await page.GetByLabel("Password", new() { Exact = true }).FillAsync(Password);
        await page.GetByLabel("Type it again").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Create the organisation" }).ClickAsync();

        // Straight into the setup wizard (task 2).
        await page.WaitForURLAsync(WebUrl("/app/get-started"));
        await Assertions.Expect(page.GetByTestId("organisation-name")).ToHaveTextAsync(organisation);
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = $"Set up {organisation}" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("get-started-done")).ToHaveTextAsync("0 of 5 steps done.");
        await page.GotoAsync(WebUrl("/app"));
        await Assertions.Expect(page.GetByTestId("display-name")).ToHaveTextAsync("Priya Shah");
        await Assertions.Expect(page.GetByTestId("home-get-started")).ToContainTextAsync($"Finish setting up {organisation}: 0 of 5 steps done.");

        // The link has done its work.
        await page.GotoAsync(link);
        await Assertions.Expect(page.GetByTestId("sign-up-used")).ToBeVisibleAsync();
        await context.DisposeAsync();
    }

    [Fact]
    public async Task SomeoneWithAnAccount_SignsInFromTheLink_AndTheOrganisationIsAddedToIt()
    {
        var email = await TestAccounts.CreateEducatorAsync(fixture, "signup-screen");
        var organisation = $"Second Site {Guid.NewGuid().ToString("N")[..6]}";
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();

        await page.GotoAsync(WebUrl("/sign-up"));
        await page.GetByLabel("Organisation name").FillAsync(organisation);
        await page.GetByLabel("Your name").FillAsync("Ella Educator");
        await page.GetByLabel("Your email").FillAsync(email);
        await page.GetByRole(AriaRole.Button, new() { Name = "Email me the link" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("sign-up-sent")).ToBeVisibleAsync();

        await page.GotoAsync(await LinkAsync(email));
        await Assertions.Expect(page.GetByTestId("sign-up-has-account")).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Sign in to continue" }).ClickAsync();
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = $"Add {organisation} to my account" }).ClickAsync();

        await page.WaitForURLAsync(WebUrl("/app/get-started"));
        await Assertions.Expect(page.GetByTestId("organisation-choice").Locator("option:checked")).ToHaveTextAsync(organisation);
        await Assertions.Expect(page.GetByTestId("organisation-choice").Locator("option")).ToHaveCountAsync(2);
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = $"Set up {organisation}" })).ToBeVisibleAsync();
        await context.DisposeAsync();
    }

    [Fact]
    public async Task ALinkThatIsntOne_SaysSo()
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/sign-up/not-a-real-link"));
        await Assertions.Expect(page.GetByTestId("sign-up-link-error")).ToBeVisibleAsync();
        await context.DisposeAsync();
    }

    private sealed record OutboxMessage(string To, string Subject, string Body, string? Link);

    /// <summary>The link in the newest sign-up email to <paramref name="to"/>.</summary>
    private async Task<string> LinkAsync(string to)
    {
        using var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        var emails = await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
        return emails.First(m => m.To == to && m.Subject.StartsWith("Finish creating", StringComparison.Ordinal)).Link!;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
