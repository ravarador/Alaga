using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.5, task 1, in a real browser on the demo data: the demo's support person opens a
/// support session into the demo centre from the support console (after being told a reason
/// is needed), lands in the centre as its director with a banner saying so, and opens its
/// children. A director there gets the email, sees who is in and why on every page, and finds the
/// opening in the audit log. The support person ends the session, is back in the console, and
/// can no longer open the centre's pages. Someone who isn't support staff can't open the console.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class SupportConsoleScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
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
    public async Task SupportOpensASessionIntoTheDemoCentre_TheCentreIsTold_AndItEnds()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var reason = $"Help with the menu upload, ticket {suffix}.";
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"support-director-{suffix}", Role.Director, DemoData.OrganisationId, DemoData.CentreId);

        // A director isn't support staff: no Support in the menu, and the console refuses them.
        var director = await SignedInAsync(directorEmail);
        await Assertions.Expect(director.GetByTestId("menu")).Not.ToContainTextAsync("Support");
        await director.GotoAsync(WebUrl("/app/support"));
        await Assertions.Expect(director.Locator("h1")).Not.ToHaveTextAsync("Support");
        Assert.DoesNotContain("/app/support", director.Url, StringComparison.Ordinal);

        // The support person has the console, and no customer of their own.
        var support = await SignedInAsync(DemoData.SupportEmail);
        await Assertions.Expect(support.GetByTestId("menu")).ToContainTextAsync("Support");
        await Assertions.Expect(support.GetByTestId("menu")).Not.ToContainTextAsync("Children");
        await support.GotoAsync(WebUrl("/app/support"));
        await Assertions.Expect(support.Locator("h1")).ToHaveTextAsync("Support");

        // A reason is needed.
        var form = support.GetByTestId("support-open");
        await form.GetByLabel("Centre", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = DemoData.CentreName });
        await form.GetByLabel("Reason, as the centre will read it").FillAsync("help");
        await form.GetByRole(AriaRole.Button, new() { Name = "Open the session" }).ClickAsync();
        await Assertions.Expect(support.GetByTestId("support-error")).ToHaveTextAsync("Write why you're opening the session, so the centre knows: at least 10 characters.");

        // Opened: into the demo centre as its director, with a banner saying so.
        form = support.GetByTestId("support-open");
        await form.GetByLabel("Centre", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = DemoData.CentreName });
        await form.GetByLabel("Reason, as the centre will read it").FillAsync(reason);
        await form.GetByRole(AriaRole.Button, new() { Name = "Open the session" }).ClickAsync();
        await support.WaitForURLAsync(WebUrl("/app"));
        await Assertions.Expect(support.GetByTestId("support-banner-own")).ToContainTextAsync($"You're in a support session at {DemoData.CentreName} until ");
        await Assertions.Expect(support.GetByTestId("menu")).ToContainTextAsync("Children");
        await support.GotoAsync(WebUrl("/app/children"));
        await Assertions.Expect(support.Locator("main")).ToContainTextAsync("Maya");

        // The director is emailed, and sees who is in and why on every page.
        using (var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") })
        {
            var emails = await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
            var toDirector = Assert.Single(emails, m => m.To == directorEmail && m.Body.Contains(reason, StringComparison.Ordinal));
            Assert.Equal($"Alaga support opened a session at {DemoData.CentreName}", toDirector.Subject);
            Assert.EndsWith("/app/audit", toDirector.Link);
        }
        await director.GotoAsync(WebUrl("/app/children"));
        var banner = director.GetByTestId("support-banner").Filter(new() { HasText = reason });
        await Assertions.Expect(banner).ToContainTextAsync($"{DemoData.SupportName} from Alaga support has a session open at {DemoData.CentreName} until ");
        await director.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(director.GetByTestId("audit-line").Filter(new() { HasText = reason }).First)
            .ToContainTextAsync($"Support session opened by {DemoData.SupportName}");

        // Ended: back in the console, and out of the centre.
        await support.GetByTestId("support-end").ClickAsync();
        await support.WaitForURLAsync(new Regex("/app/support\\?done=ended$"));
        await Assertions.Expect(support.GetByTestId("support-status")).ToHaveTextAsync("Session ended. You're no longer in the centre.");
        await Assertions.Expect(support.GetByTestId("support-session").Filter(new() { HasText = reason })).ToContainTextAsync("Ended ");
        await Assertions.Expect(support.GetByTestId("menu")).Not.ToContainTextAsync("Children");
        await support.GotoAsync(WebUrl("/app/children"));
        await Assertions.Expect(support.Locator("main")).Not.ToContainTextAsync("Maya");

        await director.GotoAsync(WebUrl("/app/children"));
        await Assertions.Expect(director.GetByTestId("support-banner").Filter(new() { HasText = reason })).ToHaveCountAsync(0);
        await director.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(director.GetByTestId("audit-line").Filter(new() { HasText = "Support session ended" }).First)
            .ToContainTextAsync($"{DemoData.SupportName} (Alaga support)");
    }

    [Fact]
    public async Task ASessionThatEndsElsewhere_LeavesTheCentreAtTheNextPage()
    {
        // As when a session runs out: it ends in the database, not from this browser.
        var reason = $"Checking the attendance report, ticket {Guid.NewGuid():N}.";
        var support = await SignedInAsync(DemoData.SupportEmail);
        await support.GotoAsync(WebUrl("/app/support"));
        var form = support.GetByTestId("support-open");
        await form.GetByLabel("Centre", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = DemoData.CentreName });
        await form.GetByLabel("Reason, as the centre will read it").FillAsync(reason);
        await form.GetByRole(AriaRole.Button, new() { Name = "Open the session" }).ClickAsync();
        await support.WaitForURLAsync(WebUrl("/app"));
        await support.GotoAsync(WebUrl("/app/children"));
        await Assertions.Expect(support.Locator("main")).ToContainTextAsync("Maya");

        await using (var db = await fixture.OpenDatabaseAsync(Alaga.Data.Tenancy.TenantScope.ForOrganisation(DemoData.OrganisationId)))
        {
            await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlAsync(db.Database,
                $"UPDATE [SupportSessions] SET [EndedAtUtc] = SYSUTCDATETIME(), [EndedByName] = N'Test' WHERE [Reason] = {reason}");
        }

        await support.GotoAsync(WebUrl("/app/children"));
        await Assertions.Expect(support.Locator("main")).Not.ToContainTextAsync("Maya");
        await Assertions.Expect(support.GetByTestId("support-banner-own")).ToHaveCountAsync(0);
        await Assertions.Expect(support.GetByTestId("menu")).Not.ToContainTextAsync("Children");
        await support.GotoAsync(WebUrl("/app/support"));
        await Assertions.Expect(support.Locator("h1")).ToHaveTextAsync("Support");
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
