using System.Net.Http.Json;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 0.2, task 7b: a director invites an educator, the educator accepts by choosing a
/// password, and lands in the app with the right organisation and menu. Accepting confirms the
/// email; the link works once.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class InvitationTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string ExpiredMessage =
        "This invitation has expired or has already been used. Ask the person who invited you to send a new one.";
    private const string ChosenPassword = "Invited-Pass-2026";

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
    public async Task DirectorInvitesAnEducator_WhoAcceptsAndSignsIn()
    {
        var email = $"new-educator-{Guid.NewGuid():N}@test.alaga.test";
        var director = await SignedInPageAsync("director@demo.alaga.test");

        await InviteAsync(director, "Nina Educator", email, "Educator");
        await Assertions.Expect(director.GetByTestId("invite-result")).ToHaveTextAsync($"Invitation sent to {email}.");
        await Assertions.Expect(director.GetByTestId("people").Locator("tr", new() { HasText = email })).ToContainTextAsync("Invited");

        var message = await MessageToAsync(email);
        Assert.Equal("Demo Director invited you to Sunrise Childcare (demo) on Alaga", message.Subject);
        Assert.NotNull(message.Link);

        var invited = await NewPageAsync();
        await AcceptAsync(invited, message.Link);
        await invited.WaitForURLAsync(WebUrl("/app"));
        await Assertions.Expect(invited.GetByTestId("display-name")).ToHaveTextAsync("Nina Educator");
        await Assertions.Expect(invited.GetByTestId("organisation-name")).ToHaveTextAsync(DemoData.OrganisationName);
        await Assertions.Expect(invited.GetByTestId("menu").GetByRole(AriaRole.Link)).ToHaveTextAsync(["Today", "Rooms", "Children", "Observations", "Planner"]);

        await director.ReloadAsync();
        await Assertions.Expect(director.GetByTestId("people").Locator("tr", new() { HasText = email })).ToContainTextAsync("Active");

        // The link can't be used again, and the chosen password works from the sign-in page.
        var again = await NewPageAsync();
        await AcceptAsync(again, message.Link);
        await Assertions.Expect(again.GetByTestId("invitation-error")).ToHaveTextAsync(ExpiredMessage);
        var signIn = await SignedInPageAsync(email, ChosenPassword);
        await Assertions.Expect(signIn.GetByTestId("display-name")).ToHaveTextAsync("Nina Educator");
    }

    [Fact]
    public async Task Invitation_IsInTheAuditLog_UnderTheInvitersName()
    {
        var email = $"audited-{Guid.NewGuid():N}@test.alaga.test";
        var director = await SignedInPageAsync("director@demo.alaga.test");

        await InviteAsync(director, "Audited Parent", email, "Parent");
        await Assertions.Expect(director.GetByTestId("invite-result")).ToBeVisibleAsync();

        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        var assignment = await db.RoleAssignments.SingleAsync(r => r.UserId == user.Id);
        Assert.Equal(Role.Parent, assignment.Role);
        Assert.Equal(DemoData.CentreId, assignment.CentreId);
        var entry = await db.AuditLog.SingleAsync(e => e.EntityType == nameof(RoleAssignment) && e.EntityId == assignment.Id.ToString());
        Assert.Equal("Demo Director", entry.ActorName);
        Assert.NotNull(entry.ActorUserId);
    }

    [Fact]
    public async Task InvitingSomeoneWithAnAccount_AddsTheRoleAndTellsThem()
    {
        var email = await TestAccounts.CreateEducatorAsync(fixture, "existing");
        var owner = await SignedInPageAsync("owner@demo.alaga.test");

        await InviteAsync(owner, "Ignored Name", email, "Parent", DemoData.CentreName);

        await Assertions.Expect(owner.GetByTestId("invite-result")).ToHaveTextAsync($"{email} already has an account. We added the role and let them know.");
        var message = await MessageToAsync(email);
        Assert.Equal("You've been added to Sunrise Childcare (demo) on Alaga", message.Subject);

        await InviteAsync(owner, "Ignored Name", email, "Parent", DemoData.CentreName);
        await Assertions.Expect(owner.GetByTestId("invite-result")).ToHaveTextAsync($"{email} already has that role here. Nothing changed.");
    }

    [Fact]
    public async Task Director_IsOfferedOnlyCentreRoles()
    {
        var director = await SignedInPageAsync("director@demo.alaga.test");

        var options = await director.GetByLabel("Role").Locator("option").AllTextContentsAsync();

        Assert.Equal(["Educator", "Parent", "Director"], options);
    }

    [Fact]
    public async Task Owner_IsOfferedEveryInvitableRole()
    {
        var owner = await SignedInPageAsync("owner@demo.alaga.test");
        await owner.GotoAsync(WebUrl("/app/people"));

        var options = await owner.GetByLabel("Role").Locator("option").AllTextContentsAsync();

        Assert.Equal(["Educator", "Parent", "Director", "Regional manager", "Billing admin", "Owner"], options);
    }

    [Fact]
    public async Task PeopleList_ShowsOnlyThisOrganisation()
    {
        var maple = await SignedInPageAsync("owner@maple.alaga.test");

        var people = maple.GetByTestId("people");

        await Assertions.Expect(people).ToContainTextAsync("owner@maple.alaga.test");
        await Assertions.Expect(people).Not.ToContainTextAsync("@demo.alaga.test");
    }

    private async Task InviteAsync(IPage page, string name, string email, string role, string? centre = null)
    {
        if (!page.Url.EndsWith("/app/people", StringComparison.Ordinal))
        {
            await page.GotoAsync(WebUrl("/app/people"));
        }
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await page.GetByLabel("Name").FillAsync(name);
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Role").SelectOptionAsync(new SelectOptionValue { Label = role });
        if (centre is not null)
        {
            await page.GetByLabel("Centre").SelectOptionAsync(new SelectOptionValue { Label = centre });
        }
        await page.GetByRole(AriaRole.Button, new() { Name = "Send invitation" }).ClickAsync();
    }

    private static async Task AcceptAsync(IPage page, string link)
    {
        await page.GotoAsync(link);
        await page.GetByLabel("Password", new() { Exact = true }).FillAsync(ChosenPassword);
        await page.GetByLabel("Type it again").FillAsync(ChosenPassword);
        await page.GetByRole(AriaRole.Button, new() { Name = "Choose password and sign in" }).ClickAsync();
    }

    private async Task<IPage> SignedInPageAsync(string email, string password = DemoData.Password)
    {
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
        if (email.EndsWith("@demo.alaga.test", StringComparison.Ordinal) || email.EndsWith("@maple.alaga.test", StringComparison.Ordinal))
        {
            await page.GotoAsync(WebUrl("/app/people"));
        }
        return page;
    }

    private async Task<OutboxMessage> MessageToAsync(string email)
    {
        using var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        var messages = await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
        return messages.First(m => m.To == email);
    }

    private sealed record OutboxMessage(string To, string Subject, string Body, string? Link);

    private async Task<IPage> NewPageAsync()
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        return await context.NewPageAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
