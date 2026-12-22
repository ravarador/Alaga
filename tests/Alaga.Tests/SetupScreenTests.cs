using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 0.3, task 5: the setup screens, against the milestone's checklist. A "Toddler 2"
/// room shows 1:5 and a maximum group of 15; a capacity of 20 warns; the other organisation sees
/// none of it; and each change is in the audit log with who made it and when.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class SetupScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string OverMaxGroup = "The capacity of 20 is more than the maximum group of 15 for toddler rooms.";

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
    public async Task MilestoneChecklist_ToddlerRoom_ShowsItsRule_WarnsOverMaxGroup_AndIsAudited()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Checklist");
        var directorEmail = await TestAccounts.CreateAccountAsync(
            fixture, "checklist-director", Role.Director, organisation.Id, organisation.CentreId);
        var page = await SignedInPageAsync(directorEmail);
        await OpenAsync(page, "/app/rooms");

        // Create a room "Toddler 2", age group toddler: it shows a 1:5 ratio and a maximum group of 15.
        await FillRoomAsync(page, "Toddler 2", "Toddler", 12);
        await page.GetByRole(AriaRole.Button, new() { Name = "Add room" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("room-status")).ToHaveTextAsync("Saved Toddler 2.");
        var row = page.GetByTestId("room").Filter(new() { HasText = "Toddler 2" });
        await Assertions.Expect(row.Locator("td")).ToHaveTextAsync(["Toddler 2", "Toddler", "1:5", "15", "1 of 3 staff", "12", "None", "None", "Change"]);
        await Assertions.Expect(page.GetByTestId("room-warning")).ToHaveCountAsync(0);

        // Set that room's capacity to 20: a warning that the maximum group is 15. It still saves.
        await page.GetByRole(AriaRole.Button, new() { Name = "Change Toddler 2" }).ClickAsync();
        // Wait for the form to hold the room, or the render that fills it would overwrite the 20.
        await Assertions.Expect(page.GetByLabel("Licensed capacity")).ToHaveValueAsync("12");
        await page.GetByLabel("Licensed capacity").FillAsync("20");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save changes" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("room-status")).ToHaveTextAsync($"Saved Toddler 2, with a warning: {OverMaxGroup}");
        await Assertions.Expect(page.GetByTestId("room-warning")).ToHaveTextAsync(OverMaxGroup);
        await Assertions.Expect(row.Locator("td").Nth(5)).ToHaveTextAsync("20");

        // Every change shows in the audit log with who made it and when.
        var log = await AuditLogAsync(organisation.Id, "Room");
        Assert.Equal([AuditAction.Added, AuditAction.Modified], log.Select(e => e.Action));
        Assert.All(log, e => Assert.Equal("Test checklist-director", e.ActorName));
        Assert.All(log, e => Assert.InRange(e.OccurredAtUtc, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(1)));
        Assert.Contains("\"LicensedCapacity\"", log[1].Changes);
    }

    [Fact]
    public async Task MilestoneChecklist_SecondOrganisation_SeesNoneOfTheRooms()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Private");
        var owner = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(owner, "/app/rooms");
        await FillRoomAsync(owner, "Secret Garden", "Preschool", 16);
        await owner.GetByRole(AriaRole.Button, new() { Name = "Add room" }).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("room-status")).ToHaveTextAsync("Saved Secret Garden.");

        var maple = await SignedInPageAsync(DemoData.SecondOrganisationLogins[0].Email);
        await OpenAsync(maple, "/app/rooms");

        await Assertions.Expect(maple.GetByRole(AriaRole.Heading, new() { Name = DemoData.SecondCentreName })).ToBeVisibleAsync();
        await Assertions.Expect(maple.Locator("main")).Not.ToContainTextAsync("Secret Garden");
        await Assertions.Expect(maple.Locator("main")).Not.ToContainTextAsync(organisation.CentreName);
    }

    [Fact]
    public async Task Owner_NamesTheOrganisation_AndAddsAndRenamesCentres()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Owner");
        var page = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/organisation");

        await page.GetByLabel("Organisation name").FillAsync("Owner Early Learning");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save name" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("setup-status")).ToContainTextAsync("Saved the organisation's name.");

        await page.GetByLabel("Centre name").FillAsync("Owner East");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add centre" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("setup-status")).ToHaveTextAsync("Added Owner East.");
        await Assertions.Expect(page.GetByTestId("centre").Locator("td:first-child")).ToHaveTextAsync(["Owner East", organisation.CentreName]);

        await page.GetByRole(AriaRole.Button, new() { Name = "Rename Owner East" }).ClickAsync();
        await page.GetByLabel("New name for Owner East").FillAsync("Owner Eastside");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("setup-status")).ToHaveTextAsync("Renamed the centre to Owner Eastside.");

        // The same centre name twice is refused.
        await page.GetByLabel("Centre name").FillAsync("Owner Eastside");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add centre" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("setup-error")).ToHaveTextAsync("There's already a centre called \"Owner Eastside\".");

        // The new centre's rooms can be set up straight away, with Ontario's rules.
        await OpenAsync(page, "/app/rooms");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Owner Eastside" })).ToBeVisibleAsync();

        Assert.Equal("Owner Early Learning", await OrganisationNameAsync(organisation.Id));
        // The test set up the first centre itself; the owner's own changes are under their name.
        var byOwner = (await AuditLogAsync(organisation.Id, "Centre")).Where(e => e.ActorName == "Test Owner-owner").ToList();
        Assert.Equal([AuditAction.Added, AuditAction.Modified], byOwner.Select(e => e.Action));
        Assert.Single(await AuditLogAsync(organisation.Id, "Organisation"), e => e.Action == AuditAction.Modified && e.ActorName == "Test Owner-owner");
    }

    [Fact]
    public async Task Director_SeesAndChangesOnlyTheirOwnCentre()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "TwoCentres");
        var owner = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(owner, "/app/organisation");
        await owner.GetByLabel("Centre name").FillAsync("TwoCentres North");
        await owner.GetByRole(AriaRole.Button, new() { Name = "Add centre" }).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("setup-status")).ToHaveTextAsync("Added TwoCentres North.");

        var directorEmail = await TestAccounts.CreateAccountAsync(
            fixture, "two-centres-director", Role.Director, organisation.Id, organisation.CentreId);
        var director = await SignedInPageAsync(directorEmail);
        await OpenAsync(director, "/app/rooms");

        await Assertions.Expect(director.GetByTestId("centre-rooms").GetByRole(AriaRole.Heading)).ToHaveTextAsync([organisation.CentreName]);
        // With one centre to manage, the form doesn't ask which one.
        await Assertions.Expect(director.GetByLabel("Centre", new() { Exact = true })).ToHaveCountAsync(0);

        // The organisation page is the owner's.
        await director.GotoAsync(WebUrl("/app/organisation"));
        await director.WaitForURLAsync(url => url.Contains("/app/not-allowed"));
    }

    [Fact]
    public async Task Educator_SeesRooms_WithoutWaysToChangeThem()
    {
        var page = await SignedInPageAsync("educator@demo.alaga.test");

        await OpenAsync(page, "/app/rooms");

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = DemoData.CentreName })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Add a room" })).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Change" })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task TwoRoomsWithOneName_AreRefused()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Duplicate");
        var page = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/rooms");
        await FillRoomAsync(page, "Sunbeams", "Infant", 10);
        await page.GetByRole(AriaRole.Button, new() { Name = "Add room" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("room-status")).ToHaveTextAsync("Saved Sunbeams.");

        await FillRoomAsync(page, "Sunbeams", "Toddler", 10);
        await page.GetByRole(AriaRole.Button, new() { Name = "Add room" }).ClickAsync();

        await Assertions.Expect(page.GetByTestId("room-error")).ToHaveTextAsync("This centre already has a room called \"Sunbeams\".");
        await Assertions.Expect(page.GetByTestId("room")).ToHaveCountAsync(1);
        Assert.Single(await AuditLogAsync(organisation.Id, "Room"));
    }

    [Fact]
    public async Task Owner_SetsOpeningHours_AndADirector_SetsAToddlerRoomsRestPeriodWithinThem()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Hours");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "hours-director", Role.Director, organisation.Id, organisation.CentreId);
        var director = await SignedInPageAsync(directorEmail);

        // No hours yet: a rest period can't be placed.
        await OpenAsync(director, "/app/rooms");
        await FillRoomAsync(director, "Busy Bees", "Toddler", 15);
        await director.GetByLabel("Rest period starts").FillAsync("13:00");
        await director.GetByLabel("Rest period lasts").FillAsync("120");
        await director.GetByRole(AriaRole.Button, new() { Name = "Add room" }).ClickAsync();
        await Assertions.Expect(director.GetByTestId("room-error")).ToHaveTextAsync("Set the centre's opening hours first, on the Organisation page.");

        var owner = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(owner, "/app/organisation");
        await Assertions.Expect(owner.GetByTestId("centre-hours")).ToHaveTextAsync("Not set");
        await owner.GetByRole(AriaRole.Button, new() { Name = $"Change hours for {organisation.CentreName}" }).ClickAsync();
        // An Ontario centre is offered Ontario's time zones only (Alberta plan, task 1).
        await Assertions.Expect(owner.GetByLabel("Time zone").Locator("option")).ToHaveTextAsync(
        [
            "Eastern time (most of Ontario)",
            "Central daylight time (northwestern Ontario west of 90° longitude, all year)",
            "Eastern standard time (Atikokan and Pickle Lake, all year)",
        ]);
        await owner.GetByLabel("Opens").FillAsync("07:00");
        await owner.GetByLabel("Closes").FillAsync("18:00");
        await owner.GetByRole(AriaRole.Button, new() { Name = "Save hours" }).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("setup-status")).ToHaveTextAsync("Saved the opening hours.");
        await Assertions.Expect(owner.GetByTestId("centre-hours")).ToHaveTextAsync("7:00 AM to 6:00 PM, Eastern time");

        // Now the toddler room takes a two-hour rest period; longer is refused.
        await OpenAsync(director, "/app/rooms");
        await FillRoomAsync(director, "Busy Bees", "Toddler", 15);
        await director.GetByLabel("Rest period starts").FillAsync("13:00");
        await director.GetByLabel("Rest period lasts").FillAsync("150");
        await director.GetByRole(AriaRole.Button, new() { Name = "Add room" }).ClickAsync();
        await Assertions.Expect(director.GetByTestId("room-error")).ToHaveTextAsync("A rest period lasts at most 2 hours (O. Reg. 137/15, s. 8(4)).");
        await director.GetByLabel("Rest period lasts").FillAsync("120");
        await director.GetByRole(AriaRole.Button, new() { Name = "Add room" }).ClickAsync();
        await Assertions.Expect(director.GetByTestId("room-status")).ToHaveTextAsync("Saved Busy Bees.");
        await Assertions.Expect(director.GetByTestId("room-rest-period")).ToHaveTextAsync("1:00 PM to 3:00 PM");

        // An infant room isn't offered one.
        await director.GetByLabel("Age group").SelectOptionAsync(new SelectOptionValue { Label = "Infant" });
        await Assertions.Expect(director.GetByLabel("Rest period starts")).ToHaveCountAsync(0);

        // Hours that would leave the rest period outside them are refused, naming the room.
        await OpenAsync(owner, "/app/organisation");
        await owner.GetByRole(AriaRole.Button, new() { Name = $"Change hours for {organisation.CentreName}" }).ClickAsync();
        await owner.GetByLabel("Closes").FillAsync("14:00");
        await owner.GetByRole(AriaRole.Button, new() { Name = "Save hours" }).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("setup-error")).ToHaveTextAsync("Busy Bees's rest period would fall outside these hours. Change it on the Rooms page first.");

        // A 24-hour centre has no opening or closing time.
        await owner.GetByLabel("Open 24 hours").CheckAsync();
        await Assertions.Expect(owner.GetByLabel("Opens")).ToHaveCountAsync(0);
        await owner.GetByRole(AriaRole.Button, new() { Name = "Save hours" }).ClickAsync();
        await Assertions.Expect(owner.GetByTestId("centre-hours")).ToHaveTextAsync("Open 24 hours, Eastern time");

        // Stored as local times plus the time zone, and in the audit log in words.
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var centre = await db.Centres.AsNoTracking().SingleAsync(c => c.Id == organisation.CentreId);
        Assert.Equal(("America/Toronto", (TimeOnly?)null, (TimeOnly?)null, true), (centre.TimeZoneId, centre.OpensAt, centre.ClosesAt, centre.IsOpen24Hours));
        var room = await db.Rooms.AsNoTracking().SingleAsync(r => r.CentreId == organisation.CentreId);
        Assert.Equal((new TimeOnly(13, 0), 120), (room.RestPeriodStartsAt, room.RestPeriodMinutes));
        var hoursChange = (await AuditLogAsync(organisation.Id, "Centre")).First(e => e.Action == AuditAction.Modified && e.Changes.Contains("OpensAt"));
        // The audit log screen reads these values as times (AuditWordsTests.OpeningHours_AreSaidInWords).
        Assert.Contains("\"OpensAt\":{\"old\":null,\"new\":\"07:00:00\"}", hoursChange.Changes);
        Assert.Contains("\"ClosesAt\":{\"old\":null,\"new\":\"18:00:00\"}", hoursChange.Changes);
    }

    private static async Task FillRoomAsync(IPage page, string name, string ageGroup, int capacity)
    {
        await page.GetByLabel("Room name").FillAsync(name);
        await page.GetByLabel("Age group").SelectOptionAsync(new SelectOptionValue { Label = ageGroup });
        await page.GetByLabel("Licensed capacity").FillAsync(capacity.ToString());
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

    private async Task<string> OrganisationNameAsync(Guid organisationId)
    {
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        return await db.Organisations.Where(o => o.Id == organisationId).Select(o => o.Name).SingleAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
