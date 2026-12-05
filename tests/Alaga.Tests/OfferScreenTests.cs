using System.Net.Http.Json;
using System.Security.Claims;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Web.Email;
using Alaga.Web.Enrollment;
using Alaga.Web.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.5, task 3, in a real browser with the demo data: the director offers a waiting child
/// a place in Busy Bees from Enrollment; the family opens the offer's email link on a phone-sized
/// screen, signed out, and accepts; the director sees the child off the waitlist with the place
/// accepted, and the audit log has the offer and the answer.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OfferScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheDirectorOffersAPlace_AndTheFamilyAcceptsOnTheirPhone()
    {
        var child = $"Otto{Guid.NewGuid().ToString("N")[..6]}";
        var parentEmail = $"{child.ToLowerInvariant()}@family.example";
        await WaitingAsync(child, parentEmail);

        var director = await SignedInAsync(DirectorEmail);
        await director.GotoAsync(WebUrl("/app/enrollment"));
        await Assertions.Expect(director.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var entry = director.GetByTestId("inquiry").Filter(new() { HasText = $"{child} Test" });
        await entry.GetByRole(AriaRole.Button, new() { Name = "Offer a place…" }).ClickAsync();
        var form = entry.GetByTestId("offer-form");
        await Assertions.Expect(form.Locator("legend")).ToHaveTextAsync($"Offer {child} Test a place");
        await form.GetByLabel("Room").SelectOptionAsync(DemoData.ToddlerRoom.Id.ToString());
        await form.GetByRole(AriaRole.Button, new() { Name = "Send the offer" }).ClickAsync();
        await Assertions.Expect(entry.GetByTestId("offer-state")).ToContainTextAsync($"Offered {DemoData.ToddlerRoom.Name}");
        await Assertions.Expect(entry.GetByTestId("offer-state")).ToContainTextAsync("Waiting for the family");

        string link;
        using (var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") })
        {
            var emails = await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
            var email = Assert.Single(emails, m => m.To == parentEmail && m.Subject.StartsWith("A place for", StringComparison.Ordinal));
            Assert.Equal($"A place for {child} at {DemoData.CentreName}", email.Subject);
            link = email.Link!;
        }

        // The family, signed out, on a phone-sized screen.
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 390, Height = 844 } });
        var family = await context.NewPageAsync();
        await family.GotoAsync(link);
        await Assertions.Expect(family.GetByRole(AriaRole.Heading, new() { Name = $"A place for {child} at {DemoData.CentreName}" })).ToBeVisibleAsync();
        await Assertions.Expect(family.GetByText(DemoData.ToddlerRoom.Name)).ToBeVisibleAsync();
        await Assertions.Expect(family.GetByText("Monday, Wednesday")).ToBeVisibleAsync();
        await family.GetByRole(AriaRole.Button, new() { Name = "Accept the place" }).ClickAsync();
        await Assertions.Expect(family.GetByTestId("offer-answer")).ToContainTextAsync("You accepted the place.");
        // Answering again isn't offered.
        await family.ReloadAsync();
        await Assertions.Expect(family.GetByRole(AriaRole.Button, new() { Name = "Accept the place" })).ToHaveCountAsync(0);
        await context.DisposeAsync();

        await director.ReloadAsync();
        await Assertions.Expect(director.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(entry).ToHaveCountAsync(0);
        var closed = director.GetByTestId("closed-inquiry").Filter(new() { HasText = $"{child} Test" });
        await Assertions.Expect(closed).ToContainTextAsync($"Accepted a place in {DemoData.ToddlerRoom.Name}");

        await director.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(director.GetByText($"Place offered: {child} Test").First).ToBeVisibleAsync();
        await Assertions.Expect(director.GetByText($"Place accepted: {child} Test").First).ToBeVisibleAsync();
    }

    [Fact]
    public async Task ALinkThatIsntOurs_SaysSo()
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/offer/not-a-real-link"));
        await Assertions.Expect(page.GetByTestId("offer-not-found")).ToBeVisibleAsync();
        await context.DisposeAsync();
    }

    /// <summary>A two-year-old on the demo centre's waitlist, as the inquiry form puts them there.</summary>
    private async Task WaitingAsync(string child, string parentEmail)
    {
        var signedOut = new ClaimsPrincipal(new ClaimsIdentity());
        var form = new InquiryService(new SignedInDatabase(fixture, signedOut), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = signedOut },
            TimeProvider.System, new DevelopmentOutbox(), new InquiryLimiter(), NullLogger<InquiryService>.Instance);
        var start = DateOnly.FromDateTime(DateTime.Today).AddMonths(2);
        var result = await form.SubmitAsync(DemoData.CentreId, new InquiryInput(
            child, "Test", start.AddMonths(-24), start, CareDays.Monday | CareDays.Wednesday, "Olive Test", parentEmail, null, null, Consent: true),
            "192.0.2.10", "https://alaga.example/");
        Assert.True(result.Sent);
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
