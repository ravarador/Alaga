using System.Globalization;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.5, task 1, in a real browser, in an organisation of its own: the director opens
/// Safety, starts a serious occurrence (a child missing and found), sees the 24-hour countdown and
/// the filing checklist, records the report to the ministry with its CCLS number, adds an update,
/// and finds it in the audit log. An educator has no Safety.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class SeriousOccurrenceScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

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
    public async Task TheDirector_StartsASeriousOccurrence_SeesTheCountdown_AndRecordsTheReport()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Occurrences");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "occurrence-director", Role.Director, organisation.Id, organisation.CentreId);
        var educatorEmail = await TestAccounts.CreateAccountAsync(fixture, "occurrence-educator", Role.Educator, organisation.Id, organisation.CentreId);

        // It happened an hour ago, and the director became aware of it straight away.
        var happened = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow.AddHours(-1), Ontario);
        var day = happened.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var time = happened.ToString("HH:mm", CultureInfo.InvariantCulture);

        var page = await SignedInAsync(directorEmail);
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Safety" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/app/safety"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("safety-no-occurrences")).ToHaveTextAsync("None recorded.");

        // Without what happened, nothing starts.
        var form = page.GetByTestId("safety-start-form");
        await form.GetByLabel("Kind of serious occurrence").SelectOptionAsync(new SelectOptionValue { Label = "Category 4: Missing or temporarily unsupervised child" });
        await form.GetByLabel("Sub-category (optional)").SelectOptionAsync(new SelectOptionValue { Label = "Missing, child found" });
        await form.GetByLabel("Day it happened").FillAsync(day);
        await form.GetByLabel("Time it happened").FillAsync(time);
        await form.GetByLabel("Day you became aware").FillAsync(day);
        await form.GetByLabel("Time you became aware").FillAsync(time);
        await form.GetByRole(AriaRole.Button, new() { Name = "Start the serious occurrence" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("safety-start-problems")).ToHaveTextAsync("Say what happened.Say what was done straight away.");
        await form.GetByLabel("What happened").FillAsync("Leo left the playground through the side gate; found on the sidewalk two minutes later.");
        await form.GetByLabel("What was done straight away").FillAsync("The gate was locked and Leo's family was called.");
        await form.GetByRole(AriaRole.Button, new() { Name = "Start the serious occurrence" }).ClickAsync();

        await page.WaitForURLAsync(url => url.Contains("/app/safety/occurrences/", StringComparison.Ordinal));
        await Assertions.Expect(page.GetByTestId("occurrence-heading")).ToHaveTextAsync("Category 4: Missing or temporarily unsupervised child (Missing, child found)");
        await Assertions.Expect(page.GetByTestId("occurrence-countdown")).ToContainTextAsync(new System.Text.RegularExpressions.Regex(@"^\s*2[23] h( \d+ min)? left to report to the ministry: due by "));
        await Assertions.Expect(page.GetByTestId("occurrence-what")).ToHaveTextAsync("Leo left the playground through the side gate; found on the sidewalk two minutes later.");
        await Assertions.Expect(page.GetByTestId("occurrence-item-label")).ToHaveTextAsync(
        [
            "Report it to the ministry in the Child Care Licensing System (CCLS) within 24 hours",
            "Tell the families of the children involved, as soon as possible",
            "Post a summary of the report and the action taken, where it can be seen, for at least 10 business days",
        ]);

        // The report to the ministry, made just now, with its CCLS number.
        await page.GetByRole(AriaRole.Button, new() { Name = "Mark done: Report it to the ministry in the Child Care Licensing System (CCLS) within 24 hours" }).ClickAsync();
        var step = page.GetByTestId("occurrence-step-form");
        await step.GetByLabel("CCLS report number").FillAsync("SO-2026-0042");
        await step.GetByRole(AriaRole.Button, new() { Name = "Record it as done" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("occurrence-status")).ToHaveTextAsync("Recorded: Reported to the ministry.");
        await Assertions.Expect(page.GetByTestId("occurrence-countdown")).ToContainTextAsync("within the 24 hours.");
        await Assertions.Expect(page.GetByTestId("occurrence-item").First.GetByTestId("occurrence-item-done")).ToContainTextAsync("SO-2026-0042. Recorded by");

        // An update says what it is.
        await page.GetByRole(AriaRole.Button, new() { Name = "Add an update" }).ClickAsync();
        var update = page.GetByTestId("occurrence-update-form");
        await update.GetByRole(AriaRole.Button, new() { Name = "Add the update" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("occurrence-step-problems")).ToHaveTextAsync("Say what the update is.");
        await update.GetByLabel("What's new").FillAsync("A new latch is on the side gate.");
        await update.GetByRole(AriaRole.Button, new() { Name = "Add the update" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("occurrence-update")).ToContainTextAsync("A new latch is on the side gate.");

        // Task 2: the posting notice, then marking it posted, with the 10 business days.
        await Assertions.Expect(page.GetByTestId("occurrence-no-notice")).ToHaveTextAsync("No notice prepared yet.");
        await Assertions.Expect(page.GetByTestId("occurrence-posting")).ToContainTextAsync("If posted today, ");
        await Assertions.Expect(page.GetByTestId("occurrence-posting")).ToContainTextAsync("10 business days after the day it goes up");
        await page.GetByRole(AriaRole.Button, new() { Name = "Prepare the posting notice" }).ClickAsync();
        var notice = page.GetByTestId("occurrence-notice-form");
        await Assertions.Expect(notice.GetByLabel("Action taken")).ToHaveValueAsync("The gate was locked and Leo's family was called.");
        await notice.GetByLabel("Action taken").FillAsync("The side gate was locked, and a new latch is on order.");
        await notice.GetByRole(AriaRole.Button, new() { Name = "Save the notice" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("occurrence-notice-problems")).ToHaveTextAsync("Write the summary of the report.");
        await notice.GetByLabel("Summary of the report").FillAsync("A child left the playground through a side gate and was found nearby within minutes.");
        await notice.GetByRole(AriaRole.Button, new() { Name = "Save the notice" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("occurrence-status")).ToHaveTextAsync("Saved the posting notice.");
        await Assertions.Expect(page.GetByTestId("occurrence-notice-summary")).ToHaveTextAsync("A child left the playground through a side gate and was found nearby within minutes.");
        var pdfPath = await page.GetByTestId("occurrence-notice-pdf").GetAttributeAsync("href") ?? "";
        var pdf = await page.APIRequest.GetAsync(WebUrl(pdfPath));
        Assert.Equal(200, pdf.Status);
        Assert.Equal("application/pdf", pdf.Headers["content-type"]);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(await pdf.BodyAsync(), 0, 4));

        await page.GetByRole(AriaRole.Button, new() { Name = "Mark done: Post a summary of the report and the action taken, where it can be seen, for at least 10 business days" }).ClickAsync();
        await page.GetByTestId("occurrence-step-form").GetByRole(AriaRole.Button, new() { Name = "Record it as done" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("occurrence-status")).ToHaveTextAsync("Recorded: Summary posted.");
        await Assertions.Expect(page.GetByTestId("occurrence-posting")).ToContainTextAsync(". Keep it up until the end of ");
        await Assertions.Expect(page.GetByTestId("occurrence-posting")).Not.ToContainTextAsync("If posted today");

        // The Safety list shows it with what is left to do.
        await page.GetByRole(AriaRole.Link, new() { Name = "← Safety" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("safety-occurrence")).ToHaveCountAsync(1);
        await Assertions.Expect(page.GetByTestId("safety-occurrence-left")).ToHaveTextAsync("1 checklist item left.");

        await page.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(page.GetByText("Serious occurrence started: Category 4: Missing or temporarily unsupervised child (Missing, child found)").First).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Serious occurrence: Reported to the ministry").First).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Serious occurrence: Posting notice prepared").First).ToBeVisibleAsync();

        // An educator can't download the notice either.
        var educatorPdf = await (await SignedInAsync(educatorEmail)).APIRequest.GetAsync(WebUrl(pdfPath), new() { MaxRedirects = 0 });
        Assert.NotEqual("application/pdf", educatorPdf.Headers.GetValueOrDefault("content-type"));

        // An educator has no Safety.
        var educator = await SignedInAsync(educatorEmail);
        await Assertions.Expect(educator.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Safety" })).ToHaveCountAsync(0);
        await educator.GotoAsync(WebUrl("/app/safety"));
        await Assertions.Expect(educator.GetByTestId("safety-occurrences")).ToHaveCountAsync(0);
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
