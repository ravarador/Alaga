using System.Net.Http.Json;
using Alaga.Data;
using Alaga.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// QA BUG-003, as QA reproduced it: a parent invited from People sees on My children the child
/// whose guardian the director added with the same email, whichever comes first. Before the fix
/// My children said "No children are linked to your account here yet" in both orders.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class InvitedParentScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string ChosenPassword = "Invited-Parent-2026";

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
    public async Task GuardianAddedFirst_ThenInvited_TheParentSeesTheChildOnAccepting()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "InviteFirstGuardian");
        var child = await AddChildAsync(organisation, "Nora", "Invite");
        var email = $"invited-parent-{Guid.NewGuid():N}@test.alaga.test";
        var owner = await SignedInPageAsync(organisation.OwnerEmail, Alaga.Data.Demo.DemoData.Password);

        // 1. The guardian, with the email, ticked "Parent or legal guardian".
        await AddGuardianAsync(owner, child, "Rita Invite", email);
        // 2. Invite the same email as a parent at the centre.
        await InviteParentAsync(owner, "Rita Invite", email, organisation.CentreName);

        // 3. The parent accepts and opens My children.
        var parent = await AcceptAsync(await InvitationLinkAsync(email));
        await parent.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(parent.GetByTestId("family-child-name")).ToHaveTextAsync(["Nora Invite"]);
        await parent.GotoAsync(WebUrl($"/app/family/{child}"));
        await Assertions.Expect(parent.GetByTestId("child-name")).ToHaveTextAsync("Nora Invite");
    }

    [Fact]
    public async Task InvitedAndAcceptedFirst_ThenAddedAsGuardian_TheParentSeesTheChild()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "InviteFirstAccount");
        var child = await AddChildAsync(organisation, "Milo", "Invite");
        var email = $"invited-first-{Guid.NewGuid():N}@test.alaga.test";
        var owner = await SignedInPageAsync(organisation.OwnerEmail, Alaga.Data.Demo.DemoData.Password);

        await InviteParentAsync(owner, "Sam Invite", email, organisation.CentreName);
        var parent = await AcceptAsync(await InvitationLinkAsync(email));
        await parent.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(parent.GetByTestId("no-family-children")).ToBeVisibleAsync();

        // What the empty page tells the family to ask for: the director adds them with this email.
        // Typed in other capitals, as people do.
        await AddGuardianAsync(owner, child, "Sam Invite", email.ToUpperInvariant());

        await parent.ReloadAsync();
        await Assertions.Expect(parent.GetByTestId("family-child-name")).ToHaveTextAsync(["Milo Invite"]);
    }

    [Fact]
    public async Task AParentAddedByHandToTwoChildren_SeesBoth()
    {
        // QA BUG-004 (WEB-088): the director adds the same parent by hand to two children, so the
        // parent is two contacts with one email. Before the fix only the older one's child showed.
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "InviteTwoChildren");
        var older = await AddChildAsync(organisation, "Ana", "Twice");
        var younger = await AddChildAsync(organisation, "Ben", "Twice");
        var email = $"invited-twice-{Guid.NewGuid():N}@test.alaga.test";
        var owner = await SignedInPageAsync(organisation.OwnerEmail, Alaga.Data.Demo.DemoData.Password);

        await AddGuardianAsync(owner, older, "Tess Twice", email);
        await InviteParentAsync(owner, "Tess Twice", email, organisation.CentreName);
        var parent = await AcceptAsync(await InvitationLinkAsync(email));
        // The second child's guardian is added after the parent accepted.
        await AddGuardianAsync(owner, younger, "Tess Twice", email);

        await parent.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(parent.GetByTestId("family-child-name")).ToHaveTextAsync(["Ana Twice", "Ben Twice"]);
        await parent.GotoAsync(WebUrl($"/app/family/{younger}"));
        await Assertions.Expect(parent.GetByTestId("child-name")).ToHaveTextAsync("Ben Twice");
    }

    [Fact]
    public async Task SomeoneWithAnAccount_InvitedAsParent_SeesTheChildWhoseGuardianTheyAre()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "InviteExisting");
        var child = await AddChildAsync(organisation, "Ezra", "Invite");
        // An educator here who is also a child's parent.
        var email = await TestAccounts.CreateAccountAsync(fixture, "invite-existing", Role.Educator, organisation.Id, organisation.CentreId);
        var owner = await SignedInPageAsync(organisation.OwnerEmail, Alaga.Data.Demo.DemoData.Password);
        await AddGuardianAsync(owner, child, "Kai Invite", email);

        await InviteParentAsync(owner, "Kai Invite", email, organisation.CentreName,
            $"{email} already has an account. We added the role and let them know.");

        var parent = await SignedInPageAsync(email, Alaga.Data.Demo.DemoData.Password);
        await parent.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(parent.GetByTestId("family-child-name")).ToHaveTextAsync(["Ezra Invite"]);
    }

    [Fact]
    public async Task ChildrenImportedWithTheParentsEmail_ShowToTheParent()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "InviteImport");
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            db.Rooms.Add(new Room
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees",
                AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var email = await TestAccounts.CreateAccountAsync(fixture, "invite-import", Role.Parent, organisation.Id, organisation.CentreId);
        var owner = await SignedInPageAsync(organisation.OwnerEmail, Alaga.Data.Demo.DemoData.Password);

        await owner.GotoAsync(WebUrl("/app/children/import"));
        await Assertions.Expect(owner.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var toddler = DateTime.Today.AddMonths(-26).ToString("yyyy-MM-dd");
        var csv = string.Join("\r\n",
            "First name,Last name,Date of birth,Room,Guardian 1 name,Guardian 1 relationship,Guardian 1 email",
            $"Ada,Import,{toddler},Busy Bees,Lee Import,Mother,{email}",
            $"Ben,Import,{toddler},Busy Bees,Lee Import,Mother,{email}",
            "");
        await owner.GetByLabel("Choose the file").SetInputFilesAsync(new FilePayload
        {
            Name = "children.csv", MimeType = "text/csv", Buffer = System.Text.Encoding.UTF8.GetBytes(csv),
        });
        await owner.GetByRole(AriaRole.Button, new() { Name = "Import 2 children" }).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("import-result")).ToContainTextAsync("Imported 2 children");

        var parent = await SignedInPageAsync(email, Alaga.Data.Demo.DemoData.Password);
        await parent.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(parent.GetByTestId("family-child-name")).ToHaveTextAsync(["Ada Import", "Ben Import"]);
    }

    [Fact]
    public async Task AnEducatorWithTheGuardiansEmail_StillSeesNoFamilyPages()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "InviteStaffEmail");
        var child = await AddChildAsync(organisation, "Ivy", "Invite");
        var educator = await TestAccounts.CreateAccountAsync(fixture, "invite-staff", Role.Educator, organisation.Id, organisation.CentreId);
        var owner = await SignedInPageAsync(organisation.OwnerEmail, Alaga.Data.Demo.DemoData.Password);

        await AddGuardianAsync(owner, child, "Staff Invite", educator);

        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        Assert.Null(await db.Contacts.Where(c => c.OrganisationId == organisation.Id && c.FullName == "Staff Invite").Select(c => c.UserId).SingleAsync());
    }

    private async Task AddGuardianAsync(IPage page, Guid childId, string name, string email)
    {
        await page.GotoAsync(WebUrl($"/app/children/{childId}"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await page.GetByLabel("Full name").FillAsync(name);
        await page.GetByLabel("Relationship").FillAsync("Parent");
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Parent or legal guardian").CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Add contact" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-status")).ToHaveTextAsync($"Saved {name}.");
    }

    private async Task InviteParentAsync(IPage page, string name, string email, string centre, string? result = null)
    {
        await page.GotoAsync(WebUrl("/app/people"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await page.GetByLabel("Name").FillAsync(name);
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Role").SelectOptionAsync(new SelectOptionValue { Label = "Parent" });
        await page.GetByLabel("Centre").SelectOptionAsync(new SelectOptionValue { Label = centre });
        await page.GetByRole(AriaRole.Button, new() { Name = "Send invitation" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("invite-result")).ToHaveTextAsync(result ?? $"Invitation sent to {email}.");
    }

    private async Task<IPage> AcceptAsync(string link)
    {
        var page = await NewPageAsync();
        await page.GotoAsync(link);
        await page.GetByLabel("Password", new() { Exact = true }).FillAsync(ChosenPassword);
        await page.GetByLabel("Type it again").FillAsync(ChosenPassword);
        await page.GetByRole(AriaRole.Button, new() { Name = "Choose password and sign in" }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
        return page;
    }

    private async Task<string> InvitationLinkAsync(string email)
    {
        using var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        var messages = await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
        var link = messages.First(m => m.To == email).Link;
        Assert.NotNull(link);
        return link;
    }

    private sealed record OutboxMessage(string To, string Subject, string Body, string? Link);

    private async Task<Guid> AddChildAsync(TestOrganisation organisation, string firstName, string lastName)
    {
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var child = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId,
            FirstName = firstName, LastName = lastName, DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-30)),
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        db.Children.Add(child);
        await db.SaveChangesAsync();
        return child.Id;
    }

    private async Task<IPage> SignedInPageAsync(string email, string password)
    {
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
        return page;
    }

    private async Task<IPage> NewPageAsync()
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        return await context.NewPageAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
