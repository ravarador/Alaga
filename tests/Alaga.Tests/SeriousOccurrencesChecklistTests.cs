using System.Globalization;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.5, task 7: the 3.5 checklist in a real browser, with the demo data alone (no setting
/// up). (1) The demo director starts a serious occurrence: the 24-hour countdown and the filing
/// checklist appear. (2) They prepare its posting notice, which shows the 10 business days, and
/// download it. (3) With a child checked in on a tablet, they start an emergency roll call: the
/// room lists who is present, and marking everyone ends it. (4) The drill log shows last month's
/// missed fire drill, and recording one marks this month done. (5) They tell the families about the
/// demo's open hazard at the north gate. (6) They write the yearly serious occurrence analysis of
/// the demo occurrences and download it. An educator has no Safety.
/// </summary>
[Collection(AspireAppCollection.Name)]
public partial class SeriousOccurrencesChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheMilestone35Checklist_WithTheDemoDataAlone()
    {
        var office = await SignedInAsync(DirectorEmail);
        await office.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await office.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Safety" }).ClickAsync();
        await office.WaitForURLAsync(url => url.EndsWith("/app/safety"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        // The demo's two past serious occurrences, their checklists done.
        await Assertions.Expect(office.GetByTestId("safety-occurrence").Filter(new() { HasText = "(Missing, child found)" }))
            .ToContainTextAsync("Checklist done.");
        await Assertions.Expect(office.GetByTestId("safety-occurrence").Filter(new() { HasText = "(Flood)" })).ToContainTextAsync("after the 24 hours");

        // (1) A serious occurrence an hour ago: the countdown and the filing checklist.
        var happened = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow.AddHours(-1), Ontario);
        var day = happened.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var time = happened.ToString("HH:mm", CultureInfo.InvariantCulture);
        var form = office.GetByTestId("safety-start-form");
        await form.GetByLabel("Kind of serious occurrence").SelectOptionAsync(new SelectOptionValue { Label = "Category 3: Life-threatening injury or illness" });
        await form.GetByLabel("Sub-category").SelectOptionAsync(new SelectOptionValue { Label = "Illness" });
        await form.GetByLabel("Day it happened").FillAsync(day);
        await form.GetByLabel("Time it happened").FillAsync(time);
        await form.GetByLabel("Day you became aware").FillAsync(day);
        await form.GetByLabel("Time you became aware").FillAsync(time);
        await form.GetByLabel("What happened").FillAsync("Maya had an allergic reaction after lunch; her epinephrine auto-injector was given and 911 called.");
        await form.GetByLabel("What was done straight away").FillAsync("Epinephrine given, 911 called, her parents met her at the hospital.");
        await form.GetByRole(AriaRole.Button, new() { Name = "Start the serious occurrence" }).ClickAsync();
        await office.WaitForURLAsync(url => url.Contains("/app/safety/occurrences/", StringComparison.Ordinal));
        await Assertions.Expect(office.GetByTestId("occurrence-heading")).ToHaveTextAsync("Category 3: Life-threatening injury or illness (Illness)");
        await Assertions.Expect(office.GetByTestId("occurrence-countdown")).ToContainTextAsync(Countdown());
        await Assertions.Expect(office.GetByTestId("occurrence-item-label")).ToHaveCountAsync(3);
        await Assertions.Expect(office.GetByTestId("occurrence-item-label").First).ToHaveTextAsync("Report it to the ministry in the Child Care Licensing System (CCLS) within 24 hours");

        // (2) The posting notice, with the 10 business days, as a PDF.
        await office.GetByRole(AriaRole.Button, new() { Name = "Prepare the posting notice" }).ClickAsync();
        var notice = office.GetByTestId("occurrence-notice-form");
        await notice.GetByLabel("Summary of the report").FillAsync("A child had a serious allergic reaction; staff gave epinephrine and called 911.");
        await notice.GetByRole(AriaRole.Button, new() { Name = "Save the notice" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("occurrence-status")).ToHaveTextAsync("Saved the posting notice.");
        await Assertions.Expect(office.GetByTestId("occurrence-posting")).ToContainTextAsync("10 business days after the day it goes up");
        await ExpectPdfAsync(office, "occurrence-notice-pdf");

        // (3) An emergency roll call, with a child checked in to Tiny Steps on a tablet.
        var tablet = await RegisteredTabletAsync();
        await UnlockAsync(tablet, "Amara Osei", "2468");
        await Tab(tablet, "Tiny Steps").ClickAsync();
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Tiny Steps" }).ClickAsync();
        // The first of the demo babies not checked in yet, if any is left.
        var babies = string.Join("|", DemoData.Children.Where(c => c.RoomId == DemoData.InfantRoom.Id).Select(c => $"{c.FirstName} {c.LastName}"));
        var checkIn = tablet.GetByRole(AriaRole.Button, new() { NameRegex = new Regex($"^Check in ({babies})$") });
        if (await checkIn.CountAsync() > 0)
        {
            var before = await Tab(tablet, "Tiny Steps").GetByTestId("room-count").TextContentAsync();
            await checkIn.First.ClickAsync();
            await Assertions.Expect(Tab(tablet, "Tiny Steps").GetByTestId("room-count")).Not.ToHaveTextAsync(before ?? "");
        }
        await office.GotoAsync(WebUrl("/app/safety"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await office.GetByTestId("safety-roll-call-form").GetByLabel("Why").FillAsync("Fire alarm");
        await office.GetByRole(AriaRole.Button, new() { Name = "Start a roll call" }).ClickAsync();
        await office.WaitForURLAsync(url => url.Contains("/app/safety/roll-calls/", StringComparison.Ordinal));
        await Assertions.Expect(office.GetByTestId("roll-call-heading")).ToHaveTextAsync("Emergency roll call: Fire alarm");
        var tinySteps = office.GetByTestId("roll-call-room").Filter(new() { HasText = "Tiny Steps" });
        await Assertions.Expect(tinySteps.GetByTestId("roll-call-person-name")).ToContainTextAsync(["Amara Osei (staff)"]);
        var accountFor = office.GetByRole(AriaRole.Button, new() { NameRegex = AccountedFor() });
        while (await accountFor.CountAsync() > 0)
        {
            var left = await accountFor.CountAsync();
            await accountFor.First.ClickAsync();
            await Assertions.Expect(accountFor).ToHaveCountAsync(left - 1);
        }
        await Assertions.Expect(office.GetByTestId("roll-call-progress")).ToContainTextAsync("Everyone is accounted for");

        // (4) The drill log: last month's fire drill is missing; this month's is recorded now.
        await office.GotoAsync(WebUrl("/app/safety"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var lastMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        var drills = office.GetByTestId("safety-drills");
        await Assertions.Expect(drills.GetByTestId("safety-drill-missed")).ToContainTextAsync(lastMonth.ToString("MMMM yyyy", CultureInfo.InvariantCulture));
        await Assertions.Expect(drills.GetByTestId("safety-drill-row").Filter(new() { HasText = "Fire alarm system test" })).ToHaveCountAsync(1);
        var drillForm = drills.GetByTestId("safety-drill-form");
        await drillForm.GetByLabel("Drill or test").SelectOptionAsync("FireDrill");
        await drillForm.GetByLabel("Minutes taken").FillAsync("2");
        await drillForm.GetByLabel("Seconds taken").FillAsync("40");
        await drillForm.GetByRole(AriaRole.Button, new() { Name = "Record it" }).ClickAsync();
        await Assertions.Expect(drillForm.GetByTestId("safety-drill-saved")).ToHaveTextAsync("Recorded: Fire drill.");
        await Assertions.Expect(drills.GetByTestId("safety-drill-status").First).ToContainTextAsync("Fire drill: done this month");

        // (5) The demo's open hazard at the north gate: the families are told.
        await office.GetByTestId("safety-hazards").GetByRole(AriaRole.Link, new() { Name = "Outdoor play space, north gate" }).ClickAsync();
        await office.WaitForURLAsync(url => url.Contains("/app/safety/hazards/", StringComparison.Ordinal));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await office.GetByTestId("hazard-families").GetByRole(AriaRole.Button, new() { Name = "Send to the families" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("hazard-status")).ToContainTextAsync("The families were told");
        await Assertions.Expect(office.GetByTestId("hazard-notice")).ToContainTextAsync("The families were told on ");

        // (6) The yearly analysis of the demo occurrences' year, written and downloaded.
        await office.GotoAsync(WebUrl("/app/safety"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var gateYear = today.AddDays(-DemoData.Occurrences[0].DaysAgo).Year;
        await office.GetByTestId("safety-analysis").GetByRole(AriaRole.Link, new() { NameRegex = new Regex($"^{gateYear}: ") }).ClickAsync();
        await office.WaitForURLAsync(url => url.Contains("/app/safety/analysis/", StringComparison.Ordinal));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(office.GetByTestId("analysis-occurrence").Filter(new() { HasText = "Leo Okafor walked through the north gate" })).ToHaveCountAsync(1);
        var written = office.GetByTestId("analysis-written");
        await written.GetByLabel("Patterns you see").FillAsync("A child got out through the north gate; one report was late because the director was away.");
        await written.GetByLabel("What will be done").FillAsync("Self-closing latch on the north gate; a second person trained to report in CCLS.");
        await written.GetByRole(AriaRole.Button, new() { Name = "Save the analysis" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("analysis-status")).ToHaveTextAsync("Analysis saved.");
        await ExpectPdfAsync(office, "analysis-pdf");

        // An educator has no Safety.
        var educator = await SignedInAsync(EducatorEmail);
        await educator.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await Assertions.Expect(educator.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Safety" })).ToHaveCountAsync(0);
    }

    [GeneratedRegex(@"\d+ h( \d+ min)? left to report to the ministry: due by ")]
    private static partial Regex Countdown();

    [GeneratedRegex("^Accounted for: ")]
    private static partial Regex AccountedFor();

    private async Task ExpectPdfAsync(IPage page, string testId)
    {
        var path = await page.GetByTestId(testId).GetAttributeAsync("href") ?? "";
        var pdf = await page.APIRequest.GetAsync(WebUrl(path));
        Assert.Equal(200, pdf.Status);
        Assert.Equal("application/pdf", pdf.Headers["content-type"]);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(await pdf.BodyAsync(), 0, 4));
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

    /// <summary>The director registers a new browser as a tablet at the demo centre; it shows the lock screen.</summary>
    private async Task<IPage> RegisteredTabletAsync()
    {
        var page = await SignedInAsync(DirectorEmail);
        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Tablet name").FillAsync("Serious occurrences checklist tablet");
        await page.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));
        return page;
    }

    private static async Task UnlockAsync(IPage tablet, string staffName, string pin)
    {
        await tablet.GetByLabel(staffName).CheckAsync();
        await tablet.GetByLabel("Your PIN").FillAsync(pin);
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
        await tablet.WaitForURLAsync(url => url.EndsWith("/tablet/home"));
        await Assertions.Expect(tablet.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(tablet.GetByTestId("tablet-unlocked-as")).ToHaveTextAsync(staffName);
    }

    private static ILocator Tab(IPage page, string room) => page.GetByTestId("room-tab").Filter(new() { HasText = room });

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
