using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 8, in a real browser: a Calgary owner prints a room's emergency sheet from
/// Safety, adds the contact it lacks, and the classroom tablet shows the same records.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class EmergencyRecordScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string Complete = "Every child's emergency record has a parent and an emergency contact, each with a phone number.";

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
    public async Task ACalgaryOwner_PrintsTheSheets_AndAddsWhatIsMissing_AndTheTabletShowsTheSame()
    {
        var organisation = await CalgaryAsync();
        var page = await SignedInAsync(organisation.OwnerEmail);

        // Safety has a sheet for each room with children, and says what is missing.
        await OpenAsync(page, "/app/safety");
        var section = page.GetByTestId("safety-emergency-records");
        await Assertions.Expect(section.GetByTestId("safety-emergency-room")).ToHaveTextAsync(["Birch 0 children", "Poplar (PDF) 2 children"]);
        await Assertions.Expect(section.GetByTestId("safety-emergency-all")).ToHaveCountAsync(0);
        await Assertions.Expect(section.GetByTestId("safety-emergency-gap")).ToHaveTextAsync(["Leo Okafor (Poplar). Missing: an emergency contact who isn't a parent."]);
        await OpenAsync(page, "/app/inspection");
        await Assertions.Expect(page.GetByTestId("inspection-emergency-gap")).ToHaveTextAsync(["Leo Okafor (Poplar). Missing: an emergency contact who isn't a parent."]);

        // The sheet opens in the browser, to print, and isn't kept by anything on the way.
        await OpenAsync(page, "/app/safety");
        var link = (await section.GetByRole(AriaRole.Link, new() { Name = "Poplar (PDF)" }).GetAttributeAsync("href"))!;
        var sheet = await page.APIRequest.GetAsync(WebUrl(link));
        Assert.Equal((200, "application/pdf", "private, no-store"), (sheet.Status, sheet.Headers["content-type"], sheet.Headers["cache-control"]));
        Assert.StartsWith("inline; filename=poplar-emergency-records-", sheet.Headers["content-disposition"], StringComparison.Ordinal);
        var text = Text(await sheet.BodyAsync());
        foreach (var expected in new[] { "Emergency records: Poplar", "911", "1-800-332-1414", "Maya Santos", "Ana Santos (Mother)", "403-555-0101", "Allergy: Peanuts (severe)", "Leo Okafor" })
        {
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }

        // Nobody else can open it, and a room that isn't there has none.
        Assert.Equal(404, (await page.APIRequest.GetAsync(WebUrl(link.Split('?')[0] + "?room=" + Guid.NewGuid()))).Status);
        Assert.Equal(404, (await page.APIRequest.GetAsync(WebUrl(link.Split('?')[0] + "?room=poplar"))).Status);
        var stranger = await SignedInAsync((await TestAccounts.CreateOrganisationAsync(fixture, "Emergencystranger")).OwnerEmail);
        Assert.Equal(404, (await stranger.APIRequest.GetAsync(WebUrl(link))).Status);
        var signedOut = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var turnedAway = await signedOut.APIRequest.GetAsync(WebUrl(link), new() { MaxRedirects = 0 });
        Assert.Equal((302, true), (turnedAway.Status, turnedAway.Headers["location"].Contains("/signin", StringComparison.Ordinal)));

        // The gap leads to Leo's page. With an aunt to call, nothing is missing, there or on Inspection.
        await section.GetByRole(AriaRole.Link, new() { Name = "Leo Okafor" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-name")).ToHaveTextAsync("Leo Okafor");
        await page.GetByLabel("Full name").FillAsync("Ife Okafor");
        await page.GetByLabel("Relationship").FillAsync("Aunt");
        await page.Locator("#contact-phone").FillAsync("403-555-0105");
        await page.Locator("#contact-emergency").CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Add contact" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-status")).ToHaveTextAsync("Saved Ife Okafor.");
        await OpenAsync(page, "/app/safety");
        await Assertions.Expect(section.GetByTestId("safety-emergency-complete")).ToHaveTextAsync(Complete);
        Assert.Contains("Ife Okafor (Aunt)", Text(await (await page.APIRequest.GetAsync(WebUrl(link))).BodyAsync()), StringComparison.Ordinal);
        await OpenAsync(page, "/app/inspection");
        await Assertions.Expect(page.GetByTestId("inspection-emergency-none")).ToHaveTextAsync(Complete);

        // The classroom tablet: the child in the room first, with who to call.
        var tablet = await UnlockedTabletAsync(page);
        await tablet.GetByTestId("room-tab").Filter(new() { HasText = "Poplar" }).ClickAsync();
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Maya Santos" }).ClickAsync();
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Emergency records", Exact = true }).ClickAsync();
        var panel = tablet.GetByTestId("emergency-panel");
        await Assertions.Expect(panel.GetByTestId("emergency-group")).ToHaveTextAsync(["In the room now (1)", "Not in the room now (1)"]);
        await Assertions.Expect(panel.GetByTestId("emergency-numbers")).ToContainTextAsync("Poison control centre 1-800-332-1414");
        var records = panel.GetByTestId("emergency-record");
        await Assertions.Expect(records.Nth(0)).ToContainTextAsync("Maya Santos");
        await Assertions.Expect(records.Nth(0)).ToContainTextAsync("Ana Santos (Mother) 403-555-0101");
        await Assertions.Expect(records.Nth(0).GetByTestId("emergency-never-release")).ToContainTextAsync("Never release to Daniel Santos (Father)");
        await Assertions.Expect(records.Nth(1)).ToContainTextAsync("Ife Okafor (Aunt) 403-555-0105");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();
        await Assertions.Expect(panel).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task AnOntarioCentre_HasNoneOfIt()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Emergencyontario");
        var page = await SignedInAsync(organisation.OwnerEmail);

        await OpenAsync(page, "/app/safety");
        await Assertions.Expect(page.GetByTestId("safety-occurrences")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("safety-emergency-records")).ToHaveCountAsync(0);
        await OpenAsync(page, "/app/inspection");
        await Assertions.Expect(page.GetByTestId("inspection-children")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("inspection-emergency")).ToHaveCountAsync(0);
        Assert.Equal(404, (await page.APIRequest.GetAsync(WebUrl($"/app/safety/emergency-records/{organisation.CentreId}.pdf"))).Status);
    }

    private static string Text(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Join(" ", document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
    }

    /// <summary>A Calgary centre with two children in one room: Maya, with everything on file, and Leo, whose father is the only contact.</summary>
    private async Task<TestOrganisation> CalgaryAsync()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Emergencycalgary");
        var made = DateTimeOffset.UtcNow;
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var centre = await db.Centres.SingleAsync(c => c.Id == organisation.CentreId);
        centre.Province = Provinces.Alberta;
        centre.TimeZoneId = "America/Edmonton";
        Room Room(string name, AgeGroup ageGroup) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = name, AgeGroup = ageGroup, LicensedCapacity = 12, CreatedAtUtc = made,
        };
        var poplar = Room("Poplar", AgeGroup.DayCare19MonthsTo2Years);
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = poplar.Id, FirstName = first, LastName = last,
            DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-28)), CreatedAtUtc = made,
        };
        var (maya, leo) = (Child("Maya", "Santos"), Child("Leo", "Okafor"));
        void Link(Child child, string name, string? phone, string relationship, bool guardian = false, bool emergency = false, PickupPermission pickup = PickupPermission.MayPickUp)
        {
            var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = name, Phone = phone, CreatedAtUtc = made };
            db.AddRange(contact, new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = contact.Id, Relationship = relationship,
                IsGuardian = guardian, IsEmergencyContact = emergency, Pickup = pickup, CreatedAtUtc = made,
            });
        }
        db.AddRange(poplar, Room("Birch", AgeGroup.DayCare3Years), maya, leo);
        Link(maya, "Ana Santos", "403-555-0101", "Mother", guardian: true);
        Link(maya, "Daniel Santos", null, "Father", guardian: true, pickup: PickupPermission.MayNotPickUp);
        Link(maya, "Ben Tran", "587-555-0102", "Neighbour", emergency: true);
        Link(leo, "Femi Okafor", "403-555-0104", "Father", guardian: true, emergency: true);
        var grace = new StaffMember { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = made };
        grace.PinHash = new PasswordHasher<StaffMember>().HashPassword(grace, "2468");
        db.AddRange(grace, new HealthAlert
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = maya.Id, Kind = HealthAlertKind.Allergy, Name = "Peanuts", IsSevere = true, Instructions = "EpiPen in the red bag", CreatedAtUtc = made,
        });
        await db.SaveChangesAsync();
        return organisation;
    }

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

    /// <summary>Turns the owner's browser into the centre's tablet, unlocked by Grace.</summary>
    private async Task<IPage> UnlockedTabletAsync(IPage page)
    {
        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Tablet name").FillAsync("Poplar tablet");
        await page.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true", StringComparison.Ordinal));
        await page.GetByLabel("Grace Mensah").CheckAsync();
        await page.GetByLabel("Your PIN").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet/home", StringComparison.Ordinal));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        return page;
    }

    private async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(WebUrl(path));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
