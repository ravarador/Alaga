using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.5, task 6, in a real browser, in an organisation of its own with one serious
/// occurrence this year: the director opens this year's analysis from Safety, sees it counted,
/// writes the patterns and what will be done, saves, and downloads the PDF for the program adviser.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OccurrenceAnalysisScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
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
    public async Task TheDirector_WritesThisYearsAnalysis_AndDownloadsIt()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Analysis");
        // A minute ago: this year at the centre unless the test runs in the first minute of the year.
        var at = DateTimeOffset.UtcNow.AddMinutes(-1);
        var year = TimeZoneInfo.ConvertTime(at, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).Year;
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            db.SeriousOccurrences.Add(new SeriousOccurrence
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId,
                Category = SeriousOccurrenceCategory.MissingOrUnsupervised, Subcategory = "Missing child, found",
                OccurredAtUtc = at, AwareAtUtc = at, WhatHappened = "Left by the side gate.", ActionTaken = "Found at once.",
                StartedAtUtc = at, StartedByName = "Dana Director",
            });
            await db.SaveChangesAsync();
        }
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "analysis-director", Role.Director, organisation.Id, organisation.CentreId);

        var page = await SignedInAsync(directorEmail);
        await page.GotoAsync(WebUrl("/app/safety"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = $"{year}: 1 serious occurrence" }).ClickAsync();

        await page.WaitForURLAsync(url => url.Contains("/app/safety/analysis/", StringComparison.Ordinal));
        await Assertions.Expect(page.GetByTestId("analysis-heading")).ToHaveTextAsync($"Serious occurrences in {year} at Analysis Main");
        await Assertions.Expect(page.GetByTestId("analysis-total")).ToHaveTextAsync("1 serious occurrence.");
        await Assertions.Expect(page.GetByTestId("analysis-by-category").Locator("tr").Nth(3)).ToContainTextAsync("Category 4: Missing or temporarily unsupervised child1");
        await Assertions.Expect(page.GetByTestId("analysis-reporting")).ToContainTextAsync("No report recorded1");
        await Assertions.Expect(page.GetByTestId("analysis-occurrence")).ToContainTextAsync("Left by the side gate.");

        var written = page.GetByTestId("analysis-written");
        await written.GetByRole(AriaRole.Button, new() { Name = "Save the analysis" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("analysis-problems")).ToContainTextAsync("Write the patterns you see");
        await written.GetByLabel("Patterns you see").FillAsync("One child left by the side gate.");
        await written.GetByLabel("What will be done").FillAsync("A self-closing latch; gate checks at transitions.");
        await written.GetByRole(AriaRole.Button, new() { Name = "Save the analysis" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("analysis-status")).ToHaveTextAsync("Analysis saved.");
        await Assertions.Expect(page.GetByTestId("analysis-prepared")).ToContainTextAsync("Last saved by Test analysis-director");

        var pdfPath = await page.GetByTestId("analysis-pdf").GetAttributeAsync("href") ?? "";
        var pdf = await page.APIRequest.GetAsync(WebUrl(pdfPath));
        Assert.Equal(200, pdf.Status);
        Assert.Equal("application/pdf", pdf.Headers["content-type"]);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(await pdf.BodyAsync(), 0, 4));

        await page.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(page.GetByText($"Serious occurrence analysis saved: {year}").First).ToBeVisibleAsync();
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
