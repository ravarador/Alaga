using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.1, task 2: the children screens, against the milestone's checklist. A guardian
/// marked "may not pick up" shows a red flag on the child's card; a peanut allergy shows as a
/// badge on the list and on the child's page; educators read but don't change; and another
/// organisation sees none of it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ChildrenScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task MilestoneChecklist_RestrictedGuardianShowsARedFlag_AndThePeanutAllergyShowsEverywhere()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Kids");
        await AddRoomAsync(organisation, "Busy Bees", AgeGroup.Toddler, 15);
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "kids-director", Role.Director, organisation.Id, organisation.CentreId);
        var page = await SignedInPageAsync(directorEmail);
        await OpenAsync(page, "/app/children");
        await Assertions.Expect(page.GetByTestId("no-children")).ToBeVisibleAsync();

        // Add a child to the toddler room: the child's own page opens.
        await page.GetByLabel("Room").SelectOptionAsync(new SelectOptionValue { Label = "Busy Bees" });
        await page.GetByLabel("First name").FillAsync("Ava");
        await page.GetByLabel("Last name").FillAsync("Lindqvist");
        await page.GetByLabel("Date of birth").FillAsync(MonthsAgo(20));
        await page.GetByRole(AriaRole.Button, new() { Name = "Add child" }).ClickAsync();
        await page.WaitForURLAsync(url => url.Contains("/app/children/") && url.Contains("added=1"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("child-name")).ToHaveTextAsync("Ava Lindqvist");
        await Assertions.Expect(page.GetByTestId("child-status")).ToHaveTextAsync("Added Ava Lindqvist. Add their guardians and any health alerts below.");
        await Assertions.Expect(page.GetByTestId("child-room")).ToHaveTextAsync("Busy Bees");
        // No health badges or pickup flags yet; only "No photos", since the family hasn't been asked (Milestone 1.4).
        await Assertions.Expect(page.GetByTestId("child-alerts").GetByTestId("health-badge")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("child-alerts").GetByTestId("pickup-flag")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("child-alerts").GetByTestId("no-photos")).ToBeVisibleAsync();

        // A guardian who may not pick up needs a reason first.
        await page.GetByLabel("Full name").FillAsync("Erik Lindqvist");
        await page.GetByLabel("Relationship").FillAsync("Father");
        await page.GetByLabel("Parent or legal guardian").CheckAsync();
        await page.GetByLabel("May not pick up", new() { Exact = true }).CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Add contact" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-error")).ToHaveTextAsync(
            "Add a note saying why this guardian may not pick up, for example the court order.");
        await page.GetByLabel("Pickup note").FillAsync("Court order of March 3, 2026. Copy in the office file.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add contact" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-status")).ToHaveTextAsync("Saved Erik Lindqvist.");

        // The red flag shows at the top of the child's card.
        await Assertions.Expect(page.GetByTestId("child-alerts").GetByTestId("pickup-flag")).ToHaveTextAsync("⛔ May not pick up: Erik Lindqvist");
        await Assertions.Expect(page.GetByTestId("contact").GetByTestId("contact-pickup")).ToHaveTextAsync("May not pick up");

        // A severe peanut allergy shows as a red badge.
        await page.GetByLabel("What it is", new() { Exact = true }).FillAsync("Peanuts");
        await page.GetByLabel("Severe, for example anaphylaxis").CheckAsync();
        await page.GetByLabel("What staff do").FillAsync("EpiPen in the red bag.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add alert" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-status")).ToHaveTextAsync("Added the alert for Peanuts.");
        var badge = page.GetByTestId("child-alerts").GetByTestId("health-badge");
        await Assertions.Expect(badge).ToHaveTextAsync("⚠ Severe: Peanuts");
        await Assertions.Expect(badge).ToHaveClassAsync("health-badge severe");

        // On the list, the child is in their room with the same badge and flag.
        await OpenAsync(page, "/app/children");
        var room = page.GetByTestId("room-children").Filter(new() { HasText = "Busy Bees" });
        var row = room.GetByTestId("child");
        await Assertions.Expect(row.GetByTestId("child-link")).ToHaveTextAsync("Ava Lindqvist");
        await Assertions.Expect(row).ToContainTextAsync("20 months");
        await Assertions.Expect(row.GetByTestId("health-badge")).ToHaveTextAsync("⚠ Severe: Peanuts");
        await Assertions.Expect(row.GetByTestId("pickup-flag")).ToHaveTextAsync("⛔ May not pick up: Erik Lindqvist");

        // Each change is in the audit log under the director's name, and on their audit screen.
        foreach (var entityType in new[] { "Child", "Contact", "ChildContact", "HealthAlert" })
        {
            var entry = Assert.Single(await AuditLogAsync(organisation.Id, entityType));
            Assert.Equal(AuditAction.Added, entry.Action);
            Assert.Equal("Test kids-director", entry.ActorName);
        }
        await OpenAsync(page, "/app/audit");
        var log = page.GetByTestId("audit-log");
        await Assertions.Expect(log).ToContainTextAsync("Added child Ava");
        await Assertions.Expect(log).ToContainTextAsync("Added health alert Peanuts");
        await Assertions.Expect(log).ToContainTextAsync("Added contact Erik Lindqvist");
    }

    [Fact]
    public async Task Director_ChangesAChildsDetails_AndRemovesAContactAndAnAlert()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "KidsEdit");
        await AddRoomAsync(organisation, "Sunflowers", AgeGroup.Toddler, 10);
        await AddRoomAsync(organisation, "Rainbows", AgeGroup.Preschool, 16);
        var childId = await AddChildAsync(organisation, "Theo", "Marsh", "Sunflowers");
        var page = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(page, $"/app/children/{childId}");

        // Move Theo to the preschool room and give his preferred name.
        await page.GetByRole(AriaRole.Button, new() { Name = "Change details" }).ClickAsync();
        await Assertions.Expect(page.GetByLabel("First name")).ToHaveValueAsync("Theo");
        await page.GetByLabel("Goes by").FillAsync("Teddy");
        await page.GetByLabel("Room").SelectOptionAsync(new SelectOptionValue { Label = "Rainbows" });
        await page.GetByRole(AriaRole.Button, new() { Name = "Save details" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-status")).ToHaveTextAsync("Saved the details.");
        await Assertions.Expect(page.GetByTestId("child-name")).ToHaveTextAsync("Teddy Marsh");
        await Assertions.Expect(page.GetByTestId("child-room")).ToHaveTextAsync("Rainbows");

        // A contact and an alert, then remove both, each after a second click.
        await page.GetByLabel("Full name").FillAsync("Priya Marsh");
        await page.GetByLabel("Relationship").FillAsync("Mother");
        await page.GetByLabel("Email").FillAsync("not-an-email");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add contact" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-error")).ToHaveTextAsync("Check the email address.");
        await page.GetByLabel("Email").FillAsync("priya@example.test");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add contact" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-status")).ToHaveTextAsync("Saved Priya Marsh.");
        await page.GetByLabel("What it is", new() { Exact = true }).FillAsync("Eggs");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add alert" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("alert")).ToHaveCountAsync(1);

        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Priya Marsh" }).ClickAsync();
        await page.GetByTestId("contact").GetByTestId("confirm-remove").ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-status")).ToHaveTextAsync("Removed Priya Marsh from this child.");
        await Assertions.Expect(page.GetByTestId("no-contacts")).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Eggs" }).ClickAsync();
        await page.GetByTestId("alert").GetByTestId("confirm-remove").ClickAsync();
        await Assertions.Expect(page.GetByTestId("no-alerts")).ToBeVisibleAsync();

        // A contact linked to no other child is removed with the link, and both are in the log.
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        Assert.False(await db.Contacts.AnyAsync(c => c.OrganisationId == organisation.Id));
        Assert.Contains(await AuditLogAsync(organisation.Id, "Contact"), e => e.Action == AuditAction.Deleted);
        Assert.Contains(await AuditLogAsync(organisation.Id, "HealthAlert"), e => e.Action == AuditAction.Deleted);
        Assert.Contains(await AuditLogAsync(organisation.Id, "Child"), e => e.Action == AuditAction.Modified);
    }

    [Fact]
    public async Task AFutureDateOfBirth_IsRefused()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "KidsFuture");
        var page = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/children");

        await page.GetByLabel("First name").FillAsync("Not");
        await page.GetByLabel("Last name").FillAsync("Yet");
        await page.GetByLabel("Date of birth").FillAsync(DateTime.Today.AddDays(30).ToString("yyyy-MM-dd"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Add child" }).ClickAsync();

        await Assertions.Expect(page.GetByTestId("child-error")).ToHaveTextAsync("The date of birth can't be in the future.");
        Assert.Empty(await AuditLogAsync(organisation.Id, "Child"));
    }

    [Fact]
    public async Task Educator_SeesTheDemoChildrenWithTheirAlerts_WithoutWaysToChangeThem()
    {
        var page = await SignedInPageAsync("educator@demo.alaga.test");
        await OpenAsync(page, "/app/children");

        var maya = page.GetByTestId("child").Filter(new() { HasText = "Maya Santos" });
        await Assertions.Expect(maya.GetByTestId("health-badge")).ToHaveTextAsync("⚠ Severe: Peanuts");
        await Assertions.Expect(maya.GetByTestId("pickup-flag")).ToHaveTextAsync($"⛔ May not pick up: {DemoData.RestrictedContactName}");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Add a child" })).ToHaveCountAsync(0);
        // Blazor's error bar stays hidden: before this task it showed on every app page, unstyled.
        await Assertions.Expect(page.Locator("#blazor-error-ui")).ToBeHiddenAsync();

        await maya.GetByTestId("child-link").ClickAsync();
        await page.WaitForURLAsync(url => url.Contains($"/app/children/{DemoData.Maya.Id}"));
        await Assertions.Expect(page.GetByTestId("child-name")).ToHaveTextAsync("Maya Santos");
        await Assertions.Expect(page.GetByTestId("child-alerts").GetByTestId("health-badge")).ToHaveTextAsync("⚠ Severe: Peanuts");
        await Assertions.Expect(page.GetByTestId("contact")).ToHaveCountAsync(2);
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Remove" })).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Change details" })).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Add a health alert" })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task PhotoConsent_IsRecordedOnTheChildsPage_AndTheNoPhotosFlagFollowsTheLatestAnswer()
    {
        // Milestone 1.4, task 1.
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Consent");
        await AddRoomAsync(organisation, "Busy Bees", AgeGroup.Toddler, 15);
        var childId = await AddChildAsync(organisation, "Ava", "Lindqvist", "Busy Bees");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "consent-director", Role.Director, organisation.Id, organisation.CentreId);
        var page = await SignedInPageAsync(directorEmail);
        await OpenAsync(page, "/app/children");
        var ava = page.GetByTestId("child").Filter(new() { HasText = "Ava Lindqvist" });
        await Assertions.Expect(ava.GetByTestId("no-photos")).ToBeVisibleAsync();

        await OpenAsync(page, $"/app/children/{childId}");
        await Assertions.Expect(page.GetByTestId("photo-consent")).ToHaveTextAsync("Not asked yet: photos of this child aren't shared.");
        await Assertions.Expect(page.GetByTestId("child-alerts").GetByTestId("no-photos")).ToBeVisibleAsync();
        // Not asked yet: the form starts on the private answer.
        await Assertions.Expect(page.GetByLabel("Not shared")).ToBeCheckedAsync();

        await page.GetByLabel("May be shared with the families of the children in them").CheckAsync();
        await page.GetByLabel("Who in the family answered, and how").FillAsync("Ana Lindqvist, on the enrolment form");
        await page.GetByRole(AriaRole.Button, new() { Name = "Record the answer" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-status")).ToHaveTextAsync("Recorded the family's answer about photos.");
        await Assertions.Expect(page.GetByTestId("photo-consent")).ToHaveTextAsync(
            "Given by Ana Lindqvist, on the enrolment form: photos may be shared with the families of the children in them.");
        await Assertions.Expect(page.GetByTestId("no-photos")).ToHaveCountAsync(0);
        await OpenAsync(page, "/app/children");
        await Assertions.Expect(ava.GetByTestId("no-photos")).ToHaveCountAsync(0);

        // QA BUG-006: opened again, the form starts on the family's answer, not on "Not shared".
        await OpenAsync(page, $"/app/children/{childId}");
        await Assertions.Expect(page.GetByLabel("May be shared with the families of the children in them")).ToBeCheckedAsync();
        await Assertions.Expect(page.GetByLabel("Not shared")).Not.ToBeCheckedAsync();

        // The family changes their mind: the flag is back, and both answers are kept.
        await page.GetByLabel("Not shared").CheckAsync();
        await page.GetByLabel("Who in the family answered, and how").FillAsync("Ana Lindqvist, by phone");
        await page.GetByRole(AriaRole.Button, new() { Name = "Record the answer" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("photo-consent")).ToHaveTextAsync("Declined by Ana Lindqvist, by phone: photos of this child aren't shared.");
        await Assertions.Expect(page.GetByTestId("child-alerts").GetByTestId("no-photos")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("photo-consent-history").Locator("li")).ToHaveCountAsync(2);
        await Assertions.Expect(page.GetByTestId("photo-consent-history").Locator("li").First).ToContainTextAsync("Declined by Ana Lindqvist, by phone");
        await Assertions.Expect(page.GetByLabel("Not shared")).ToBeCheckedAsync();
        await OpenAsync(page, $"/app/children/{childId}");
        await Assertions.Expect(page.GetByLabel("Not shared")).ToBeCheckedAsync();
        Assert.Equal(2, (await AuditLogAsync(organisation.Id, "PhotoConsent")).Count);
    }

    [Fact]
    public async Task AnotherOrganisation_CantSeeTheDemoChildren_EvenByTheirAddress()
    {
        var page = await SignedInPageAsync(DemoData.SecondOrganisationLogins[0].Email);
        await OpenAsync(page, "/app/children");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = DemoData.SecondCentreName })).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("main")).Not.ToContainTextAsync("Maya");

        await OpenAsync(page, $"/app/children/{DemoData.Maya.Id}");

        await Assertions.Expect(page.GetByTestId("child-not-found")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("main")).Not.ToContainTextAsync("Peanuts");
    }

    [Fact]
    public async Task Parent_IsSentToTheirOwnPage_NotTheCentresChildren()
    {
        var page = await SignedInPageAsync("parent@demo.alaga.test");
        await page.GotoAsync(WebUrl("/app/children"));

        // Their own pages arrived in task 6 (FamilyScreenTests).
        await page.WaitForURLAsync(WebUrl("/app/family"));
        await Assertions.Expect(page.Locator("main")).Not.ToContainTextAsync("Leo");

        await OpenAsync(page, $"/app/children/{DemoData.Leo.Id}");
        await Assertions.Expect(page.GetByTestId("child-not-found")).ToBeVisibleAsync();
    }

    // Ten days more than the months, so the age reads the same whether the server's Ontario date
    // or this machine's date is a day ahead.
    private static string MonthsAgo(int months) => DateTime.Today.AddMonths(-months).AddDays(-10).ToString("yyyy-MM-dd");

    private async Task<Guid> AddRoomAsync(TestOrganisation organisation, string name, AgeGroup ageGroup, int capacity)
    {
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var room = new Room
        {
            Id = Guid.NewGuid(),
            OrganisationId = organisation.Id,
            CentreId = organisation.CentreId,
            Name = name,
            AgeGroup = ageGroup,
            LicensedCapacity = capacity,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        db.Rooms.Add(room);
        await db.SaveChangesAsync();
        return room.Id;
    }

    private async Task<Guid> AddChildAsync(TestOrganisation organisation, string firstName, string lastName, string roomName)
    {
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var room = await db.Rooms.SingleAsync(r => r.CentreId == organisation.CentreId && r.Name == roomName);
        var child = new Child
        {
            Id = Guid.NewGuid(),
            OrganisationId = organisation.Id,
            CentreId = organisation.CentreId,
            RoomId = room.Id,
            FirstName = firstName,
            LastName = lastName,
            DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-28)),
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        db.Children.Add(child);
        await db.SaveChangesAsync();
        return child.Id;
    }

    /// <summary>Opens an interactive page and waits for Blazor to start, so typing isn't lost to the second render.</summary>
    private async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(WebUrl(path));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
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

    private async Task<List<AuditEntry>> AuditLogAsync(Guid organisationId, string entityType)
    {
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        return await db.AuditLog.AsNoTracking()
            .Where(e => e.OrganisationId == organisationId && e.EntityType == entityType)
            .OrderBy(e => e.Id)
            .ToListAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
