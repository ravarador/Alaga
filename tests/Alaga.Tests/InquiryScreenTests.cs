using System.Net.Http.Json;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.5, task 1, in a real browser with the demo data: the director copies the centre's
/// inquiry form link from Enrollment; a family opens it signed out, on a phone-sized screen, is told
/// what is missing, then sends an inquiry and gets an email that it arrived; the director sees it on
/// Enrollment and in the audit log.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class InquiryScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string DirectorEmail = "director@demo.alaga.test";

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
    public async Task AFamilyAsksAboutAPlace_SignedOut_AndTheDirectorSeesIt()
    {
        var child = $"Noah{Guid.NewGuid().ToString("N")[..6]}";
        var parentEmail = $"{child.ToLowerInvariant()}@family.example";

        var director = await SignedInAsync(DirectorEmail);
        await director.GotoAsync(WebUrl("/app/enrollment"));
        await Assertions.Expect(director.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var link = (await director.GetByTestId("inquiry-link").TextContentAsync())!.Trim();
        Assert.EndsWith($"/inquire/{DemoData.CentreId}", link);

        // Signed out, on a phone-sized screen.
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 390, Height = 844 } });
        var family = await context.NewPageAsync();
        await family.GotoAsync(link);
        await Assertions.Expect(family.GetByRole(AriaRole.Heading, new() { Name = $"Ask {DemoData.CentreName} about a place" })).ToBeVisibleAsync();
        await family.GetByRole(AriaRole.Button, new() { Name = "Send the inquiry" }).ClickAsync();
        var problems = family.GetByTestId("inquiry-problems");
        await Assertions.Expect(problems).ToContainTextAsync("Enter your child's first and last name.");
        await Assertions.Expect(problems).ToContainTextAsync("Tick the box to let the centre keep these details and contact you.");

        var today = DateOnly.FromDateTime(DateTime.Today);
        await family.GetByLabel("First name").FillAsync(child);
        await family.GetByLabel("Last name").FillAsync("Tremblay");
        await family.GetByLabel("Date of birth (or the expected date)").FillAsync(today.AddYears(-2).ToString("yyyy-MM-dd"));
        await family.GetByLabel("Start date").FillAsync(today.AddMonths(4).ToString("yyyy-MM-dd"));
        await family.GetByLabel("Monday").CheckAsync();
        await family.GetByLabel("Thursday").CheckAsync();
        await family.GetByLabel("Your name").FillAsync("Claire Tremblay");
        await family.GetByLabel("Email").FillAsync(parentEmail);
        await family.GetByLabel("Anything else the centre should know (optional)").FillAsync("He has a peanut allergy.");
        await family.GetByLabel(new System.Text.RegularExpressions.Regex("may keep these details")).CheckAsync();
        await family.GetByRole(AriaRole.Button, new() { Name = "Send the inquiry" }).ClickAsync();
        await Assertions.Expect(family.GetByTestId("inquiry-sent")).ToContainTextAsync($"{DemoData.CentreName} has your inquiry");
        await context.DisposeAsync();

        using (var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") })
        {
            var emails = await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
            var email = Assert.Single(emails, m => m.To == parentEmail);
            Assert.Equal($"Your inquiry to {DemoData.CentreName}", email.Subject);
        }

        await director.ReloadAsync();
        var inquiry = director.GetByTestId("inquiry").Filter(new() { HasText = child });
        await Assertions.Expect(inquiry).ToContainTextAsync($"{child} Tremblay");
        await Assertions.Expect(inquiry).ToContainTextAsync("Monday, Thursday");
        await Assertions.Expect(inquiry).ToContainTextAsync(parentEmail);
        await Assertions.Expect(inquiry).ToContainTextAsync("He has a peanut allergy.");

        await director.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(director.GetByText($"Inquiry received: {child} Tremblay").First).ToBeVisibleAsync();
    }

    [Fact]
    public async Task ALinkToNoCentre_SaysSo()
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl($"/inquire/{Guid.NewGuid()}"));
        await Assertions.Expect(page.GetByTestId("inquiry-not-found")).ToBeVisibleAsync();
        await context.DisposeAsync();
    }

    private sealed record OutboxMessage(string To, string Subject, string Body, string? Link);

    private async Task<IPage> SignedInAsync(string email)
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
