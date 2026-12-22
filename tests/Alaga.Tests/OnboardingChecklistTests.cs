using System.Net.Http.Json;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.1's checklist in a real browser, run as a brand-new centre would (the build plan's
/// rule for Phase 4), with no demo data: sign up a new organisation and set up its centre and
/// rooms with the wizard; download the template and import children and families from it, where
/// a bad row is reported by its line number and the rest import. The checklist's third line, the
/// centre's own Stripe account, waits for task 3.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OnboardingChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string Password = "Onboarding-Test-2026";

    /// <summary>Five children for the wizard's two rooms; line 5 (Ethan) has no date of birth.</summary>
    private static readonly string SamplePath = Path.Combine(AppContext.BaseDirectory, "TestData", "onboarding-children.csv");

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
    public async Task MilestoneChecklist_SignUp_TheWizard_AndTheImport()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = $"Maple Grove Child Care {suffix}";
        var email = $"onboarding-{suffix}@signup.example";
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, AcceptDownloads = true });
        var page = await context.NewPageAsync();

        // 1. Sign up a new organisation, then set up its centre and rooms with the wizard.
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByRole(AriaRole.Link, new() { Name = "Create an organisation" }).ClickAsync();
        await page.GetByLabel("Organisation name").FillAsync(organisation);
        await page.GetByLabel("Your name").FillAsync("Priya Shah");
        await page.GetByLabel("Your email").FillAsync(email);
        await page.GetByRole(AriaRole.Button, new() { Name = "Email me the link" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("sign-up-sent")).ToBeVisibleAsync();
        await page.GotoAsync(await LinkAsync(email));
        await page.GetByLabel("Password", new() { Exact = true }).FillAsync(Password);
        await page.GetByLabel("Type it again").FillAsync(Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Create the organisation" }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/get-started"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();

        await page.GetByLabel("Centre name").FillAsync("Maple Grove");
        await page.GetByLabel("Province").SelectOptionAsync(new SelectOptionValue { Label = "Ontario" });
        await page.GetByLabel("Opens").FillAsync("07:30");
        await page.GetByLabel("Closes").FillAsync("17:30");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save the centre" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("get-started-centre")).ToHaveTextAsync("Maple Grove: 7:30 AM to 5:30 PM, Eastern time.");
        await AddRoomAsync(page, "Little Sprouts", "Infant", 10, sleepCheckMinutes: 15);
        await AddRoomAsync(page, "Big Explorers", "Preschool", 24);
        await Assertions.Expect(page.GetByTestId("get-started-room")).ToHaveCountAsync(2);
        await Assertions.Expect(page.GetByTestId("get-started-room-warning")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("get-started-done")).ToHaveTextAsync("2 of 5 steps done.");

        // 2. Import children and families from the template: the bad row is reported by its line, the rest import.
        await page.Locator("[data-testid=get-started-step][data-step=children]").GetByRole(AriaRole.Link, new() { Name = "Import children" }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/children/import"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var download = await page.RunAndWaitForDownloadAsync(() => page.GetByTestId("template-link").ClickAsync());
        var template = await File.ReadAllLinesAsync((await download.PathAsync())!);
        var sample = await File.ReadAllLinesAsync(SamplePath);
        Assert.Equal(template[0].TrimStart('﻿'), sample[0].TrimStart('﻿')); // The sample is the template, filled in.

        await page.GetByLabel("Choose the file").SetInputFilesAsync(SamplePath);
        await Assertions.Expect(page.GetByTestId("import-summary")).ToContainTextAsync("4 children ready to import into Maple Grove.");
        var bad = page.GetByTestId("import-row").Filter(new() { HasText = "Ethan" });
        await Assertions.Expect(bad.Locator("td:first-child")).ToHaveTextAsync("5");
        await Assertions.Expect(bad.GetByTestId("import-row-state")).ToHaveTextAsync("Enter the date of birth.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Import 4 children" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("import-result")).ToContainTextAsync("Imported 4 children into Maple Grove");
        await Assertions.Expect(page.GetByTestId("import-result")).ToContainTextAsync("Skipped 1.");

        // The children are in the wizard's rooms, and the wizard ticks the step.
        await page.GotoAsync(WebUrl("/app/children"));
        await Assertions.Expect(page.GetByTestId("room-children").Filter(new() { HasText = "Little Sprouts" }).GetByTestId("child")).ToHaveCountAsync(2);
        await Assertions.Expect(page.GetByTestId("room-children").Filter(new() { HasText = "Big Explorers" }).GetByTestId("child")).ToHaveCountAsync(2);
        await page.GotoAsync(WebUrl("/app/get-started"));
        await Assertions.Expect(page.GetByTestId("get-started-children")).ToHaveTextAsync("4 children at Maple Grove.");
        await Assertions.Expect(page.GetByTestId("get-started-done")).ToHaveTextAsync("3 of 5 steps done.");
        await context.DisposeAsync();
    }

    private static async Task AddRoomAsync(IPage page, string name, string ageGroup, int capacity, int? sleepCheckMinutes = null)
    {
        await page.GetByLabel("Room name").FillAsync(name);
        await page.GetByLabel("Age group").SelectOptionAsync(ageGroup);
        await page.GetByLabel("Licensed capacity").FillAsync(capacity.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await page.GetByLabel(new System.Text.RegularExpressions.Regex("^Check each sleeping child every"))
            .FillAsync(sleepCheckMinutes?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add the room" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("get-started-status")).ToHaveTextAsync($"Added {name}. Add the next room, or go on to the staff.");
    }

    private sealed record OutboxMessage(string To, string Subject, string Body, string? Link);

    private async Task<string> LinkAsync(string to)
    {
        using var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        var emails = await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
        return emails.First(m => m.To == to && m.Subject.StartsWith("Finish creating", StringComparison.Ordinal)).Link!;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
