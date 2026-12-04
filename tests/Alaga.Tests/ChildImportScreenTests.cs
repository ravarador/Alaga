using System.Text;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.1, task 3: importing children from a spreadsheet, against the milestone's
/// checklist ("Import the sample spreadsheet of 40 children; each lands in the right room"),
/// with siblings sharing one guardian, bad rows reported by line number, and a second import of
/// the same file adding nothing.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ChildImportScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly string SamplePath = Path.Combine(AppContext.BaseDirectory, "TestData", "sample-children-40.csv");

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
    public async Task MilestoneChecklist_TheSampleSpreadsheetsFortyChildren_EachLandInTheRightRoom()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Import");
        foreach (var room in DemoData.Rooms)
        {
            await AddRoomAsync(organisation, room.Name, room.AgeGroup, room.LicensedCapacity);
        }
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "import-director", Role.Director, organisation.Id, organisation.CentreId);
        var page = await SignedInPageAsync(directorEmail);
        await OpenAsync(page, "/app/children");
        await page.GetByTestId("import-link").ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/app/children/import"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();

        await page.GetByLabel("Choose the file").SetInputFilesAsync(SamplePath);
        await Assertions.Expect(page.GetByTestId("import-summary")).ToHaveTextAsync($"40 children ready to import into {organisation.CentreName}.");
        await Assertions.Expect(page.GetByTestId("import-row")).ToHaveCountAsync(40);
        await page.GetByRole(AriaRole.Button, new() { Name = "Import 40 children" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("import-result")).ToContainTextAsync($"Imported 40 children into {organisation.CentreName}");

        // Each child is in the room the spreadsheet names.
        var expected = SampleRows().ToDictionary(r => (r["First name"], r["Last name"]), r => r["Room"]);
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var children = await db.Children.Include(c => c.Room).Where(c => c.OrganisationId == organisation.Id).ToListAsync();
            Assert.Equal(40, children.Count);
            Assert.All(children, c => Assert.Equal(expected[(c.FirstName, c.LastName)], c.Room?.Name));

            // Three pairs of siblings share their first guardian: one contact, linked to both.
            var shared = await db.ChildContacts.Where(l => l.OrganisationId == organisation.Id)
                .GroupBy(l => l.ContactId).Where(g => g.Count() > 1).CountAsync();
            Assert.Equal(3, shared);
            var peanut = await db.HealthAlerts.SingleAsync(a => a.OrganisationId == organisation.Id && a.Name == "Peanuts");
            Assert.True(peanut.IsSevere);
        }
        var audited = await AuditLogAsync(organisation.Id, "Child");
        Assert.Equal(40, audited.Count);
        Assert.All(audited, e => Assert.Equal("Test import-director", e.ActorName));

        // The list shows them by room, with the severe allergy as a badge.
        await page.GetByTestId("see-children").ClickAsync();
        await Assertions.Expect(page.GetByTestId("room-children").Filter(new() { HasText = "Tiny Steps" }).GetByTestId("child")).ToHaveCountAsync(8);
        await Assertions.Expect(page.GetByTestId("child").Filter(new() { HasText = "Sofia Nguyen" }).GetByTestId("health-badge"))
            .ToHaveTextAsync(["⚠ Severe: Peanuts", "⚠ Severe: Tree nuts"]);

        // Importing the same file again adds nothing.
        await OpenAsync(page, "/app/children/import");
        await page.GetByLabel("Choose the file").SetInputFilesAsync(SamplePath);
        await Assertions.Expect(page.GetByTestId("import-summary")).ToHaveTextAsync(
            $"0 children ready to import into {organisation.CentreName}. 40 children are already here and will be skipped.");
        await Assertions.Expect(page.GetByTestId("import-button")).ToBeDisabledAsync();
    }

    [Fact]
    public async Task BadRows_AreReportedByLineNumber_AndTheRestImport()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "ImportBad");
        await AddRoomAsync(organisation, "Busy Bees", AgeGroup.Toddler, 15);
        var page = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/children/import");

        var csv = string.Join("\r\n",
            "First name,Last name,Date of birth,Room,Guardian 1 name,Guardian 1 email,Favourite colour",
            "Maya,Santos,2025-02-04,Busy Bees,Ana Santos,ana@example.com,Blue",
            "Leo,Okafor,03/04/2025,Busy Bees,,,Green",
            "Aria,Chen,2025-05-01,Butterflies,,,Red",
            "Maya,Santos,2025-02-04,Busy Bees,,,Blue",
            "");
        await page.GetByLabel("Choose the file").SetInputFilesAsync(new FilePayload
        {
            Name = "children.csv",
            MimeType = "text/csv",
            Buffer = Encoding.UTF8.GetBytes(csv),
        });

        await Assertions.Expect(page.GetByTestId("import-summary")).ToHaveTextAsync(
            $"1 child ready to import into {organisation.CentreName}. 3 rows have problems and will be skipped; fix them in the file and import it again.");
        await Assertions.Expect(page.GetByTestId("ignored-columns")).ToHaveTextAsync("These columns aren't in the template and were ignored: Favourite colour.");
        var states = page.GetByTestId("import-row-state");
        await Assertions.Expect(states).ToHaveTextAsync([
            "Will be added",
            "\"03/04/2025\" in Date of birth isn't a date we can read. Write it as year-month-day, for example 2025-02-04.",
            $"There's no room \"Butterflies\" at {organisation.CentreName}. Its rooms are Busy Bees.",
            "The same child is on line 2.",
        ]);
        await Assertions.Expect(page.GetByTestId("import-row").Locator("td:first-child")).ToHaveTextAsync(["2", "3", "4", "5"]);

        await page.GetByRole(AriaRole.Button, new() { Name = "Import 1 child" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("import-result")).ToHaveTextAsync(
            $"Imported 1 child into {organisation.CentreName}, with 1 new guardian or contact. Skipped 3.");
        Assert.Single(await AuditLogAsync(organisation.Id, "Child"));

        // The same file again: Maya is now already here, on both of her lines.
        await page.GetByLabel("Choose the file").SetInputFilesAsync(new FilePayload
        {
            Name = "children.csv",
            MimeType = "text/csv",
            Buffer = Encoding.UTF8.GetBytes(csv),
        });
        await Assertions.Expect(page.GetByTestId("import-summary")).ToHaveTextAsync(
            $"0 children ready to import into {organisation.CentreName}. 2 children are already here and will be skipped. "
            + "2 rows have problems and will be skipped; fix them in the file and import it again.");
    }

    [Fact]
    public async Task TheTemplate_Downloads_WithTheColumnHeadings()
    {
        var page = await SignedInPageAsync("director@demo.alaga.test");
        await OpenAsync(page, "/app/children/import");

        var download = await page.RunAndWaitForDownloadAsync(() => page.GetByTestId("template-link").ClickAsync());

        Assert.Equal("alaga-children-template.csv", download.SuggestedFilename);
        var text = await File.ReadAllTextAsync(await download.PathAsync());
        Assert.StartsWith("First name,Last name,Goes by,Date of birth,Room,First day,Guardian 1 name", text.TrimStart('﻿'));
    }

    [Fact]
    public async Task Educator_CantImport()
    {
        var page = await SignedInPageAsync("educator@demo.alaga.test");
        await OpenAsync(page, "/app/children");
        await Assertions.Expect(page.GetByTestId("import-link")).ToHaveCountAsync(0);

        await OpenAsync(page, "/app/children/import");

        await Assertions.Expect(page.GetByTestId("import-not-allowed")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByLabel("Choose the file")).ToHaveCountAsync(0);
    }

    /// <summary>The sample file's rows by column. It has no quoted commas, so a plain split reads it.</summary>
    private static IEnumerable<Dictionary<string, string>> SampleRows()
    {
        var lines = File.ReadAllLines(SamplePath, Encoding.UTF8);
        var header = lines[0].TrimStart('﻿').Split(',');
        return lines.Skip(1).Where(l => l.Length > 0)
            .Select(l => header.Zip(l.Split(',')).ToDictionary(p => p.First, p => p.Second));
    }

    private async Task AddRoomAsync(TestOrganisation organisation, string name, AgeGroup ageGroup, int capacity)
    {
        await using var services = await TestAccounts.ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        db.Rooms.Add(new Room
        {
            Id = Guid.NewGuid(),
            OrganisationId = organisation.Id,
            CentreId = organisation.CentreId,
            Name = name,
            AgeGroup = ageGroup,
            LicensedCapacity = capacity,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Opens an interactive page and waits for Blazor to start, so typing isn't lost to the second render.</summary>
    private async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(WebUrl(path));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
    }

    private async Task<IPage> SignedInPageAsync(string email)
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, AcceptDownloads = true });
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
            .ToListAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
