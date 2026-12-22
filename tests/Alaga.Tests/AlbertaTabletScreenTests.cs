using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 4: a classroom tablet at a Calgary daycare, in a real browser. Seven
/// two-year-olds are too many for one educator awake (1:6) and fine while every one of them has a
/// nap logged (1:12), until one wakes. The supervisor counts in the out-of-school room.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AlbertaTabletScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly string[] FirstNames = ["Ava", "Ben", "Cleo", "Dev", "Eli", "Fay", "Gus"];
    private static readonly TimeZoneInfo Alberta = TimeZoneInfo.FindSystemTimeZoneById("America/Edmonton");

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
    public async Task OnACalgaryTablet_TheRestRatioFollowsTheNaps()
    {
        var organisation = await CalgaryAsync();
        var director = await TestAccounts.CreateAccountAsync(fixture, "calgary-tablet-director", Role.Director, organisation.Id, organisation.CentreId);
        var tablet = await UnlockedTabletAsync(director, organisation.CentreName);

        // Sam, the supervisor, is with the school-aged children, and counts there.
        await Tab(tablet, "After school").ClickAsync();
        await tablet.Locator("#staff-sign-in").SelectOptionAsync(new SelectOptionValue { Label = "Sam Rivera" });
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to After school" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("staff-in-room")).ToContainTextAsync("Sam Rivera");
        await Assertions.Expect(tablet.GetByTestId("ratio-summary")).ToHaveTextAsync("0 children here · 1 staff member counting · 0 needed");
        await Assertions.Expect(tablet.GetByText("(doesn't count toward the ratio)")).ToHaveCountAsync(0);

        // Grace alone with six two-year-olds is at the limit; the seventh is over.
        await Tab(tablet, "Poplar").ClickAsync();
        await tablet.Locator("#staff-sign-in").SelectOptionAsync(new SelectOptionValue { Label = "Grace Mensah" });
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Poplar" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("ratio-rule")).ToHaveTextAsync("19 months to under 3 years: ratio 1:6, groups of up to 12");
        foreach (var name in FirstNames.Take(6))
        {
            await tablet.GetByRole(AriaRole.Button, new() { Name = $"Check in {name} Tester" }).ClickAsync();
        }
        await Assertions.Expect(tablet.GetByTestId("ratio-full")).ToBeVisibleAsync();
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Gus Tester" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("ratio-warning")).ToContainTextAsync(
            "Poplar needs 2 staff for 7 children; 1 signed in. Alta. Reg. 143/2008, Schedule 1, s. 27(1).");

        // All seven fall asleep: one educator is enough.
        var now = await PastMidnightAsync();
        var asleep = now.TimeOfDay > TimeSpan.FromMinutes(10) ? now.AddMinutes(-10) : now.Date;
        foreach (var name in FirstNames)
        {
            await tablet.GetByLabel($"Select {name} Tester").CheckAsync();
        }
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Add to the report of selected" }).ClickAsync();
        await tablet.GetByLabel("What", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Nap" });
        await tablet.GetByLabel("Fell asleep").FillAsync($"{asleep:HH:mm}");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Save for 7 children" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("ratio-rule")).ToHaveTextAsync("19 months to under 3 years: rest ratio 1:12 while every child is asleep, groups of up to 12");
        await Assertions.Expect(tablet.GetByTestId("ratio-warning")).ToHaveCountAsync(0);
        await Assertions.Expect(tablet.GetByTestId("ratio-ok")).ToBeVisibleAsync();

        // Ava wakes: the room is back on its full ratio at once.
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Ava Tester" }).ClickAsync();
        await tablet.GetByRole(AriaRole.Button, new() { NameRegex = new("^Change the nap at ") }).ClickAsync();
        await tablet.GetByLabel("Woke").FillAsync($"{TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Alberta):HH:mm}");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Save the change" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("ratio-rule")).ToHaveTextAsync("19 months to under 3 years: ratio 1:6, groups of up to 12");
        await Assertions.Expect(tablet.GetByTestId("ratio-warning")).ToContainTextAsync("Poplar needs 2 staff for 7 children; 1 signed in.");
        await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);

        // It was saved: the same after a reload.
        await tablet.ReloadAsync();
        await Assertions.Expect(tablet.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Tab(tablet, "Poplar").ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("ratio-warning")).ToContainTextAsync("Poplar needs 2 staff for 7 children; 1 signed in.");
    }

    /// <summary>Now in Calgary. Just after midnight a nap has no room to start and end today, so the test waits it out: two minutes at most.</summary>
    private static async Task<DateTime> PastMidnightAsync()
    {
        var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Alberta).DateTime;
        if (now.TimeOfDay < TimeSpan.FromMinutes(2))
        {
            await Task.Delay(TimeSpan.FromMinutes(2) - now.TimeOfDay);
            now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Alberta).DateTime;
        }
        return now;
    }

    /// <summary>An organisation whose centre is a Calgary daycare with an out-of-school room, seven two-year-olds, an educator and a supervisor.</summary>
    private async Task<TestOrganisation> CalgaryAsync()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Calgarytablet");
        var made = DateTimeOffset.UtcNow;
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var centre = await db.Centres.SingleAsync(c => c.Id == organisation.CentreId);
        centre.Province = Provinces.Alberta;
        centre.TimeZoneId = Alberta.Id;
        Room Room(string name, AgeGroup ageGroup, int capacity) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = name,
            AgeGroup = ageGroup, LicensedCapacity = capacity, CreatedAtUtc = made,
        };
        var poplar = Room("Poplar", AgeGroup.DayCare19MonthsTo2Years, 12);
        db.AddRange(poplar, Room("After school", AgeGroup.OutOfSchoolCare, 30));
        db.AddRange(FirstNames.Select(name => new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = poplar.Id,
            FirstName = name, LastName = "Tester", DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-28)), CreatedAtUtc = made,
        }));
        db.AddRange(new[] { ("Grace Mensah", StaffKind.Employee), ("Sam Rivera", StaffKind.Supervisor) }.Select(s => new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = s.Item1, Kind = s.Item2, CreatedAtUtc = made,
        }));
        await db.SaveChangesAsync();
        return organisation;
    }

    private async Task<IPage> UnlockedTabletAsync(string directorEmail, string centreName)
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(directorEmail);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));

        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Staff member").SelectOptionAsync(new SelectOptionValue { Label = $"Grace Mensah ({centreName})" });
        await page.GetByLabel("New PIN").FillAsync("2468");
        await page.GetByLabel("The same PIN again").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Set PIN" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("tablets-status")).ToHaveTextAsync("PIN set.");
        await page.GetByLabel("Tablet name").FillAsync("Poplar tablet");
        await page.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));

        await page.GetByLabel("Grace Mensah").CheckAsync();
        await page.GetByLabel("Your PIN").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet/home"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        return page;
    }

    private static ILocator Tab(IPage page, string room) => page.GetByTestId("room-tab").Filter(new() { HasText = room });

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
