using System.Globalization;
using Alaga.Data.Demo;
using Microsoft.Playwright;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.6, task 4: the 3.6 checklist in a real browser, with the demo data alone (no setting
/// up but the sleep check interval, which is the centre's own policy, as in the 1.6 checklist).
/// (1) The demo director opens Inspection: it lists Aria's unsigned incident report, Jordan's
/// expired first aid and, once Tiny Steps checks every 15 minutes, the 40 minutes Isla slept
/// unchecked. (2) They download Busy Bees' records for last month as one PDF, which holds each day's
/// attendance and daily reports. An educator has no Inspection.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class InspectionChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private const string DirectorEmail = "director@demo.alaga.test";

    private const string EducatorEmail = "educator@demo.alaga.test";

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
    public async Task TheMilestone36Checklist_WithTheDemoDataAlone()
    {
        var office = await SignedInAsync(DirectorEmail);

        // The sleep check interval is the centre's policy: the walk-through sets Tiny Steps' to 15 minutes.
        await office.GotoAsync(WebUrl("/app/rooms"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await office.GetByRole(AriaRole.Button, new() { Name = "Change Tiny Steps" }).ClickAsync();
        await Assertions.Expect(office.GetByLabel("Room name")).ToHaveValueAsync("Tiny Steps");
        await office.GetByLabel("Check each sleeping child every").FillAsync("15");
        await office.GetByRole(AriaRole.Button, new() { Name = "Save changes" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("room-status")).ToContainTextAsync("Saved Tiny Steps");

        // (1) The dashboard lists what is missing: unsigned incidents, expired checks, gaps in sleep checks.
        await office.GotoAsync(WebUrl("/app"));
        await office.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await office.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Inspection" }).ClickAsync();
        await office.WaitForURLAsync(url => url.EndsWith("/app/inspection"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(office.GetByTestId("inspection-summary")).ToContainTextAsync("things to look at.");

        var aria = office.GetByTestId("inspection-incident").Filter(new() { HasText = "Aria Chen" });
        await Assertions.Expect(aria).ToContainTextAsync("Playground.");
        await Assertions.Expect(aria).ToContainTextAsync("not signed.");

        await Assertions.Expect(office.GetByTestId("inspection-credential").Filter(new() { HasText = "Jordan Lee" }))
            .ToContainTextAsync("First aid: overdue");

        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(-DemoData.InspectionDaysAgo);
        var gap = office.GetByTestId("inspection-sleep-gap").Filter(new() { HasText = "from 1:00 PM to 1:40 PM" });
        await Assertions.Expect(gap).ToHaveTextAsync(
            $"Isla Campbell, {day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)}: no check for 40 minutes, from 1:00 PM to 1:40 PM. Tiny Steps checks every 15 minutes.");

        // (2) One room's records for a month as a single PDF pack: Busy Bees, last month (the default month).
        var pack = office.GetByTestId("inspection-pack");
        await pack.GetByLabel("Room").SelectOptionAsync(new SelectOptionValue { Label = "Busy Bees" });
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var first = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        var last = first.AddMonths(1).AddDays(-1);
        await Assertions.Expect(pack.GetByLabel("Month")).ToHaveValueAsync(first.ToString("yyyy-MM", CultureInfo.InvariantCulture));
        var download = await office.RunAndWaitForDownloadAsync(() => pack.GetByTestId("inspection-pack-download").ClickAsync());
        Assert.Equal($"busy-bees-records-{first:yyyy-MM-dd}-to-{last:yyyy-MM-dd}.pdf", download.SuggestedFilename);
        using (var document = PdfDocument.Open(await File.ReadAllBytesAsync((await download.PathAsync())!)))
        {
            var text = string.Join(" ", document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
            Assert.Contains($"Busy Bees: records, {first.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)} to {last.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)}", text);
            Assert.Contains(first.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture), text);
            Assert.Contains(last.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture), text);
            Assert.Contains("8:00 AM: Aria Chen checked in.", text);
            Assert.Contains("4:45 PM: Olivia Martin checked out.", text);
            Assert.Contains("Napped 12:45 PM to 2:15 PM (1 h 30 min).", text);
            Assert.Contains("Lunch:", text);
        }

        // An educator has no Inspection.
        var educator = await SignedInAsync(EducatorEmail);
        await Assertions.Expect(educator.GetByTestId("menu")).ToBeVisibleAsync();
        await Assertions.Expect(educator.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Inspection" })).ToHaveCountAsync(0);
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

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
