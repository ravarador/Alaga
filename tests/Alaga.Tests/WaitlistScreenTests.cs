using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.5, task 2, in a real browser with the demo data: the director writes the centre's
/// waitlist policy; a family sees it on the inquiry form, sends an inquiry, and opens the link from
/// their email on a phone-sized screen to see their child's place and the policy; the director
/// gives the child a priority, takes them off the waitlist with a reason, and the family's link
/// says so; the director puts the child back; the audit log has each step.
/// </summary>
[Collection(AspireAppCollection.Name)]
public partial class WaitlistScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheDirectorRunsTheWaitlist_AndTheFamilySeesTheirPlace()
    {
        var child = $"Ivy{Guid.NewGuid().ToString("N")[..6]}";
        var parentEmail = $"{child.ToLowerInvariant()}@family.example";
        var policy = $"Siblings of children here go first, then everyone by the date they asked. Being on the list is free. ({child})";

        var director = await SignedInAsync(DirectorEmail);
        await director.GotoAsync(WebUrl("/app/enrollment"));
        await Assertions.Expect(director.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await director.GetByLabel("Policy", new() { Exact = true }).FillAsync(policy);
        await director.GetByRole(AriaRole.Button, new() { Name = "Save the policy" }).ClickAsync();
        await Assertions.Expect(director.GetByTestId("policy-saved")).ToBeVisibleAsync();
        var link = (await director.GetByTestId("inquiry-link").TextContentAsync())!.Trim();

        // The family, signed out on a phone-sized screen, reads the policy and asks about a place for a baby.
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 390, Height = 844 } });
        var family = await context.NewPageAsync();
        await family.GotoAsync(link);
        await family.GetByText($"How {DemoData.CentreName} orders its waitlist").ClickAsync();
        await Assertions.Expect(family.GetByTestId("inquiry-policy")).ToContainTextAsync(policy);
        var today = DateOnly.FromDateTime(DateTime.Today);
        await family.GetByLabel("First name").FillAsync(child);
        await family.GetByLabel("Last name").FillAsync("Test");
        await family.GetByLabel("Date of birth (or the expected date)").FillAsync(today.AddMonths(-3).ToString("yyyy-MM-dd"));
        await family.GetByLabel("Start date").FillAsync(today.AddMonths(6).ToString("yyyy-MM-dd"));
        await family.GetByLabel("Tuesday").CheckAsync();
        await family.GetByLabel("Your name").FillAsync("Iris Test");
        await family.GetByLabel("Email").FillAsync(parentEmail);
        await family.GetByLabel(new Regex("may keep these details")).CheckAsync();
        await family.GetByRole(AriaRole.Button, new() { Name = "Send the inquiry" }).ClickAsync();
        await Assertions.Expect(family.GetByTestId("inquiry-sent")).ToContainTextAsync("on the centre's waitlist");

        string positionLink;
        using (var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") })
        {
            var emails = await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
            positionLink = Assert.Single(emails, m => m.To == parentEmail).Link!;
        }
        await family.GotoAsync(positionLink);
        await Assertions.Expect(family.GetByRole(AriaRole.Heading, new() { Name = $"Your child's place at {DemoData.CentreName}" })).ToBeVisibleAsync();
        await Assertions.Expect(family.GetByTestId("waitlist-position")).ToHaveTextAsync(PlaceText());
        await Assertions.Expect(family.GetByTestId("waitlist-policy")).ToHaveTextAsync(policy);
        await Assertions.Expect(family.GetByText(child)).ToHaveCountAsync(1); // Only in the policy this test wrote: the page shows no names.

        // The director sees the baby in the infant group, gives a priority, then takes them off.
        await director.ReloadAsync();
        await Assertions.Expect(director.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var entry = director.GetByTestId("inquiry").Filter(new() { HasText = $"{child} Test" });
        await Assertions.Expect(entry).ToContainTextAsync("Tuesday");
        var infants = director.GetByTestId("waitlist-group").Filter(new() { HasText = "Infant" });
        await Assertions.Expect(infants).ToBeVisibleAsync();
        await entry.GetByLabel("Priority").SelectOptionAsync(new SelectOptionValue { Label = "Sibling at the centre" });
        await Assertions.Expect(entry.GetByTestId("waitlist-place")).ToHaveTextAsync("1.");

        await entry.GetByRole(AriaRole.Button, new() { Name = "Take off the waitlist…" }).ClickAsync();
        await entry.GetByLabel($"Why is {child} Test coming off the waitlist?").FillAsync("The family took a place elsewhere");
        await entry.GetByRole(AriaRole.Button, new() { Name = "Take off the waitlist", Exact = true }).ClickAsync();
        var closed = director.GetByTestId("closed-inquiry").Filter(new() { HasText = $"{child} Test" });
        await Assertions.Expect(closed).ToContainTextAsync("The family took a place elsewhere");
        await Assertions.Expect(entry).ToHaveCountAsync(0);

        await family.ReloadAsync();
        await Assertions.Expect(family.GetByTestId("waitlist-closed")).ToBeVisibleAsync();

        await closed.GetByRole(AriaRole.Button, new() { Name = "Put back on the waitlist" }).ClickAsync();
        await Assertions.Expect(entry).ToBeVisibleAsync();
        await family.ReloadAsync();
        await Assertions.Expect(family.GetByTestId("waitlist-position")).ToHaveTextAsync(PlaceText());
        await context.DisposeAsync();

        await director.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(director.GetByText($"Waitlist priority set: {child} Test").First).ToBeVisibleAsync();
        await Assertions.Expect(director.GetByText($"Taken off the waitlist: {child} Test").First).ToBeVisibleAsync();
        await Assertions.Expect(director.GetByText($"Back on the waitlist: {child} Test").First).ToBeVisibleAsync();
    }

    [Fact]
    public async Task ALinkThatIsntOurs_SaysSo()
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/waitlist/not-a-real-link"));
        await Assertions.Expect(page.GetByTestId("waitlist-not-found")).ToBeVisibleAsync();
        await context.DisposeAsync();
    }

    // Other tests' inquiries share the demo centre, so the place is any place in the infant group.
    [GeneratedRegex(@"^\s*\d+(st|nd|rd|th) of \d+ waiting in the infant group\.\s*$")]
    private static partial Regex PlaceText();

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
