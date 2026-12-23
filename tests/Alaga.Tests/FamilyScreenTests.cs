using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.1, task 6, and the milestone's checklist item "A parent login sees only their own
/// children": the parent's pages are server-rendered, show the children the parent is a guardian
/// of and nothing of anyone else's, in their organisation only.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class FamilyScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task MilestoneChecklist_TheDemoParentSeesOnlyMaya_ServerRendered_WithoutThePickupList()
    {
        var page = await SignedInPageAsync("parent@demo.alaga.test");

        // The menu takes them to their own pages, which render without a live connection.
        await page.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "My children" }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/family"));
        await Assertions.Expect(page.Locator("main[data-render-mode=static]")).ToBeVisibleAsync();
        var children = page.GetByTestId("family-child");
        await Assertions.Expect(children).ToHaveCountAsync(1);
        await Assertions.Expect(children.GetByTestId("family-child-name")).ToHaveTextAsync("Maya Santos");
        await Assertions.Expect(children.GetByTestId("health-badge")).ToContainTextAsync("Peanuts");
        await Assertions.Expect(page.Locator("main")).Not.ToContainTextAsync("Leo");

        await children.GetByRole(AriaRole.Link, new() { Name = "Maya Santos" }).ClickAsync();
        await page.WaitForURLAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
        await Assertions.Expect(page.GetByTestId("child-name")).ToHaveTextAsync("Maya Santos");
        await Assertions.Expect(page.GetByTestId("child-room")).ToHaveTextAsync("Busy Bees");
        await Assertions.Expect(page.GetByTestId("alert")).ToContainTextAsync("EpiPen");
        // Who may not pick her up, and why, stays with the staff.
        await Assertions.Expect(page.Locator("main")).Not.ToContainTextAsync(DemoData.RestrictedContactName);
        await Assertions.Expect(page.Locator("main")).Not.ToContainTextAsync("Court order");

        // Another child's page, by its address, isn't there for them.
        await page.GotoAsync(WebUrl($"/app/family/{DemoData.Leo.Id}"));
        await Assertions.Expect(page.GetByTestId("child-not-found")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("main")).Not.ToContainTextAsync("Okafor");

        // The staff pages send them to their own.
        await page.GotoAsync(WebUrl("/app/children"));
        await page.WaitForURLAsync(WebUrl("/app/family"));
        await page.GotoAsync(WebUrl($"/app/children/{DemoData.Leo.Id}"));
        await Assertions.Expect(page.GetByTestId("child-not-found")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task OnlyAGuardianLinkedToTheAccount_InTheSameOrganisation_SeesAChild()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Families");
        var parentEmail = await TestAccounts.CreateAccountAsync(fixture, "families-parent", Role.Parent, organisation.Id, organisation.CentreId);
        var restrictedEmail = await TestAccounts.CreateAccountAsync(fixture, "families-restricted", Role.Parent, organisation.Id, organisation.CentreId);
        var grandparentEmail = await TestAccounts.CreateAccountAsync(fixture, "families-grandparent", Role.Parent, organisation.Id, organisation.CentreId);
        var educatorEmail = await TestAccounts.CreateAccountAsync(fixture, "families-educator", Role.Educator, organisation.Id, organisation.CentreId);
        var elsewhere = await TestAccounts.CreateOrganisationAsync(fixture, "FamiliesElsewhere");

        var own = await AddChildAsync(organisation.Id, organisation.CentreId, "Iris", "Novak");
        var sibling = await AddChildAsync(organisation.Id, organisation.CentreId, "Oskar", "Novak");
        var otherFamily = await AddChildAsync(organisation.Id, organisation.CentreId, "Theo", "Brandt");
        var otherOrganisation = await AddChildAsync(elsewhere.Id, elsewhere.CentreId, "Wren", "Novak");

        var parent = await UserIdAsync(parentEmail);
        var parentContact = await AddContactAsync(organisation.Id, "Petra Novak", parent);
        await LinkAsync(organisation.Id, own, parentContact, "Mother", isGuardian: true, PickupPermission.MayPickUp);
        await LinkAsync(organisation.Id, sibling, parentContact, "Mother", isGuardian: true, PickupPermission.MayPickUp);
        // The same account is linked in another organisation, but isn't signed in to it.
        var elsewhereContact = await AddContactAsync(elsewhere.Id, "Petra Novak", parent);
        await LinkAsync(elsewhere.Id, otherOrganisation, elsewhereContact, "Mother", isGuardian: true, PickupPermission.MayPickUp);

        // A guardian under, say, a court order, and a grandparent who isn't a guardian.
        var restrictedContact = await AddContactAsync(organisation.Id, "Marek Novak", await UserIdAsync(restrictedEmail));
        await LinkAsync(organisation.Id, own, restrictedContact, "Father", isGuardian: true, PickupPermission.MayNotPickUp, "Court order (test)");
        var grandparentContact = await AddContactAsync(organisation.Id, "Hana Novak", await UserIdAsync(grandparentEmail));
        await LinkAsync(organisation.Id, own, grandparentContact, "Grandmother", isGuardian: false, PickupPermission.MayPickUp);

        // The parent sees their two children, and nothing of the other family or organisation.
        var page = await SignedInPageAsync(parentEmail);
        await page.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(page.GetByTestId("family-child-name")).ToHaveTextAsync(["Iris Novak", "Oskar Novak"]);
        foreach (var notTheirs in new[] { otherFamily, otherOrganisation })
        {
            await page.GotoAsync(WebUrl($"/app/family/{notTheirs}"));
            await Assertions.Expect(page.GetByTestId("child-not-found")).ToBeVisibleAsync();
        }
        await page.GotoAsync(WebUrl($"/app/family/{sibling}"));
        await Assertions.Expect(page.GetByTestId("child-name")).ToHaveTextAsync("Oskar Novak");

        // The restricted guardian, the grandparent and a staff member see no children here.
        foreach (var email in new[] { restrictedEmail, grandparentEmail, educatorEmail })
        {
            var other = await SignedInPageAsync(email);
            await other.GotoAsync(WebUrl("/app/family"));
            await Assertions.Expect(other.GetByTestId("no-family-children")).ToBeVisibleAsync();
            await other.GotoAsync(WebUrl($"/app/family/{own}"));
            await Assertions.Expect(other.GetByTestId("child-not-found")).ToBeVisibleAsync();
            await other.Context.CloseAsync();
        }
    }

    [Fact]
    public async Task APhotoTheCentreAdded_ShowsToTheParent_ThroughTheirOwnLink()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "FamilyPhoto");
        var parentEmail = await TestAccounts.CreateAccountAsync(fixture, "familyphoto-parent", Role.Parent, organisation.Id, organisation.CentreId);
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "familyphoto-director", Role.Director, organisation.Id, organisation.CentreId);
        var childId = await AddChildAsync(organisation.Id, organisation.CentreId, "Lina", "Haddad");
        var contact = await AddContactAsync(organisation.Id, "Samir Haddad", await UserIdAsync(parentEmail));
        await LinkAsync(organisation.Id, childId, contact, "Father", isGuardian: true, PickupPermission.MayPickUp);

        var director = await SignedInPageAsync(directorEmail);
        await director.GotoAsync(WebUrl($"/app/children/{childId}"));
        await Assertions.Expect(director.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await director.Locator(".heading").GetByTestId("photo-input")
            .SetInputFilesAsync(Path.Combine(AppContext.BaseDirectory, "TestData", "phone-photo-turned.jpg"));
        await Assertions.Expect(director.GetByTestId("child-status")).ToHaveTextAsync("Saved the photo of Lina Haddad.");
        var directorsLink = await director.Locator(".heading").GetByTestId("avatar-photo").GetAttributeAsync("src");

        var parent = await SignedInPageAsync(parentEmail);
        await parent.GotoAsync(WebUrl("/app/family"));
        var photo = parent.GetByTestId("family-child").GetByTestId("avatar-photo");
        await Assertions.Expect(photo).ToHaveAttributeAsync("alt", "Photo of Lina Haddad");
        await Assertions.Expect(photo).ToHaveJSPropertyAsync("complete", true);
        Assert.True(await photo.EvaluateAsync<int>("i => i.naturalWidth") > 0, "The photo didn't load for the parent.");
        var parentsLink = await photo.GetAttributeAsync("src");
        Assert.NotEqual(directorsLink, parentsLink);
        // The director's link is no good to the parent.
        Assert.Equal(404, (await parent.Context.APIRequest.GetAsync(WebUrl("/" + directorsLink))).Status);
    }

    private async Task<Guid> UserIdAsync(string email)
    {
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        return (await users.FindByEmailAsync(email))!.Id;
    }

    private async Task<Guid> AddChildAsync(Guid organisationId, Guid centreId, string firstName, string lastName)
    {
        var child = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisationId, CentreId = centreId,
            FirstName = firstName, LastName = lastName,
            DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-30)), CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        await SaveAsync(child);
        return child.Id;
    }

    private async Task<Guid> AddContactAsync(Guid organisationId, string fullName, Guid userId)
    {
        var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisationId, FullName = fullName, UserId = userId, CreatedAtUtc = DateTimeOffset.UtcNow };
        await SaveAsync(contact);
        return contact.Id;
    }

    private Task LinkAsync(Guid organisationId, Guid childId, Guid contactId, string relationship, bool isGuardian, PickupPermission pickup, string? note = null) =>
        SaveAsync(new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = organisationId, ChildId = childId, ContactId = contactId,
            Relationship = relationship, IsGuardian = isGuardian, Pickup = pickup, PickupNote = note, CreatedAtUtc = DateTimeOffset.UtcNow,
        });

    private async Task SaveAsync(object row)
    {
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        db.Add(row);
        await db.SaveChangesAsync();
    }

    private async Task<IPage> SignedInPageAsync(string email)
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
