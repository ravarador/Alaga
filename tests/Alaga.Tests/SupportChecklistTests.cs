using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.5, task 4: the build plan's 4.5 checklist, in a real browser, on the demo data.
/// "Open a support session into a customer's centre; they're told it was opened and why, and it's
/// in the audit log": the demo's support person opens a session into Sunrise Main Street; the
/// demo's owner, regional manager and director are emailed with the reason (its educator,
/// billing admin and parents are not), the director sees who is in and why on their pages, and the audit log has the
/// opening, a change the support person makes, and the end, each by the support person.
/// "The status page shows current uptime": signed out, the status page reads the uptime as a
/// percentage, measured each minute.
/// The third item, every test and checklist after the .NET 12 upgrade, waits for .NET 12 (task 3).
/// </summary>
[Collection(AspireAppCollection.Name)]
public class SupportChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string OwnerEmail = "owner@demo.alaga.test";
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
    public async Task TheDemo_WalksThroughThe45Checklist()
    {
        var reason = $"Help with Busy Bees' capacity, ticket {Guid.NewGuid().ToString("N")[..6]}.";
        var room = DemoData.ToddlerRoom;

        // 1. A support session into the demo centre, from the support console.
        var support = await SignedInAsync(DemoData.SupportEmail);
        await support.GotoAsync(WebUrl("/app/support"));
        var form = support.GetByTestId("support-open");
        await form.GetByLabel("Centre", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = DemoData.CentreName });
        await form.GetByLabel("Reason, as the centre will read it").FillAsync(reason);
        await form.GetByRole(AriaRole.Button, new() { Name = "Open the session" }).ClickAsync();
        await support.WaitForURLAsync(WebUrl("/app"));
        await Assertions.Expect(support.GetByTestId("support-banner-own")).ToContainTextAsync($"You're in a support session at {DemoData.CentreName} until ");

        try
        {
            // The support person changes something, as the centre's director could, and puts it back.
            await ChangeCapacityAsync(support, room.Name, room.LicensedCapacity, room.LicensedCapacity + 1);
            await ChangeCapacityAsync(support, room.Name, room.LicensedCapacity + 1, room.LicensedCapacity);
        }
        finally
        {
            await RestoreCapacityAsync(room);
        }

        // 2. They're told it was opened, and why: the demo's owner, regional manager and director by
        // email...
        using (var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") })
        {
            var told = (await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [])
                .Where(m => m.Body.Contains(reason, StringComparison.Ordinal))
                .ToList();
            var to = told.Select(m => m.To).ToList();
            Assert.Contains(OwnerEmail, to);
            Assert.Contains(DirectorEmail, to);
            Assert.Contains(DemoData.RegionalManager.Email, to);
            foreach (var notTold in DemoData.Logins.Where(l => l.Email is not OwnerEmail and not DirectorEmail).Append(DemoData.FrenchParent))
            {
                Assert.DoesNotContain(notTold.Email, to);
            }
            Assert.All(told, m => Assert.Equal($"Alaga support opened a session at {DemoData.CentreName}", m.Subject));
            Assert.All(told, m => Assert.Contains(DemoData.SupportName, m.Body, StringComparison.Ordinal));
        }

        // ...and the director, signed in, sees who is in and why on their pages.
        var director = await SignedInAsync(DirectorEmail);
        var banner = director.GetByTestId("support-banner").Filter(new() { HasText = reason });
        await Assertions.Expect(banner).ToContainTextAsync($"{DemoData.SupportName} from Alaga support has a session open at {DemoData.CentreName} until ");
        await director.GotoAsync(WebUrl("/app/rooms"));
        await Assertions.Expect(director.GetByTestId("support-banner").Filter(new() { HasText = reason })).ToBeVisibleAsync();

        // The support person ends it from the banner.
        await support.GetByTestId("support-end").ClickAsync();
        await support.WaitForURLAsync(new Regex("/app/support\\?done=ended$"));
        await Assertions.Expect(support.GetByTestId("support-session").Filter(new() { HasText = reason })).ToContainTextAsync("Ended ");

        // 3. It's in the audit log: the opening with its reason, the change and the end, each by
        // the support person, newest first.
        await director.GotoAsync(WebUrl("/app/audit"));
        var lines = director.GetByTestId("audit-line");
        var opened = lines.Filter(new() { HasText = reason }).Filter(new() { HasText = "Support session opened" });
        await Assertions.Expect(opened).ToHaveCountAsync(1);
        await Assertions.Expect(opened).ToContainTextAsync($"Support session opened by {DemoData.SupportName}");
        var byThem = lines.Filter(new() { HasText = $"{DemoData.SupportName} (Alaga support)" });
        var changes = byThem.Filter(new() { HasText = $"Changed room {room.Name}" });
        await Assertions.Expect(changes.Nth(0)).ToContainTextAsync($"Licensed capacity: {room.LicensedCapacity + 1} → {room.LicensedCapacity}");
        await Assertions.Expect(changes.Nth(1)).ToContainTextAsync($"Licensed capacity: {room.LicensedCapacity} → {room.LicensedCapacity + 1}");
        await Assertions.Expect(byThem.Filter(new() { HasText = "Support session ended" }).First).ToBeVisibleAsync();

        // The banner has gone from the director's pages.
        await director.GotoAsync(WebUrl("/app/rooms"));
        await Assertions.Expect(director.GetByTestId("support-banner").Filter(new() { HasText = reason })).ToHaveCountAsync(0);

        // 4. The status page, signed out, shows current uptime: the website records its first
        // minute as it starts, so a percentage is there within a minute or so.
        var visitor = await (await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true })).NewPageAsync();
        var percent = new Regex(@"^\d{1,3}(\.\d{1,2})?% in the last 24 hours, \d{1,3}(\.\d{1,2})?% in the last 30 days$");
        var deadline = DateTime.UtcNow.AddSeconds(90);
        string uptime;
        do
        {
            await visitor.GotoAsync(WebUrl("/status"));
            await Assertions.Expect(visitor.GetByRole(AriaRole.Heading, new() { Name = "System status" })).ToBeVisibleAsync();
            await Assertions.Expect(visitor.GetByTestId("uptime")).ToBeVisibleAsync();
            uptime = await visitor.GetByTestId("uptime").InnerTextAsync();
        }
        while (!percent.IsMatch(uptime) && DateTime.UtcNow < deadline && await Delay());
        Assert.Matches(percent, uptime);
        await Assertions.Expect(visitor.GetByTestId("uptime-measured")).ToContainTextAsync("Measured each minute since ");
        await Assertions.Expect(visitor.GetByTestId("uptime-measured")).ToContainTextAsync("; last up ");
    }

    private static async Task<bool> Delay()
    {
        await Task.Delay(TimeSpan.FromSeconds(5));
        return true;
    }

    private async Task ChangeCapacityAsync(IPage page, string roomName, int from, int to)
    {
        await page.GotoAsync(WebUrl("/app/rooms"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = $"Change {roomName}" }).ClickAsync();
        // The form shows the room's capacity before it is changed, or the change could be overwritten.
        await Assertions.Expect(page.GetByLabel("Licensed capacity")).ToHaveValueAsync(from.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await page.GetByLabel("Licensed capacity").FillAsync(to.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await page.GetByRole(AriaRole.Button, new() { Name = "Save changes" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("room-status")).ToContainTextAsync($"Saved {roomName}");
        await Assertions.Expect(page.GetByTestId("room").Filter(new() { HasText = roomName }).Locator("td").Nth(5))
            .ToHaveTextAsync(to.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Puts the demo room back if the walkthrough stopped half-way, for the tests after it.</summary>
    private async Task RestoreCapacityAsync(DemoData.DemoRoom room)
    {
        await using var db = await fixture.OpenDatabaseAsync(Alaga.Data.Tenancy.TenantScope.ForOrganisation(DemoData.OrganisationId));
        await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlAsync(db.Database,
            $"UPDATE [Rooms] SET [LicensedCapacity] = {room.LicensedCapacity} WHERE [Id] = {room.Id} AND [LicensedCapacity] <> {room.LicensedCapacity}");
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
