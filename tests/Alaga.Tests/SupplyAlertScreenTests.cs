using System.Globalization;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.3, task 5, in a real browser with the demo data: the 1.3 checklist's item "A
/// 'diapers running low' alert reaches the parent right away". An educator adds the alert to
/// Maya's report on the tablet; within seconds, without anyone sending the report, the demo parent
/// sees it at the top of Maya's page and has it by email in the development outbox. The demo
/// clock is the whole test site's, so the test always puts it back.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class SupplyAlertScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private const string DirectorEmail = "director@demo.alaga.test";

    private const string ParentEmail = "parent@demo.alaga.test";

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
    public async Task ADiapersRunningLowAlert_ReachesTheParentRightAway()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            // Six days from now, a day no other test uses.
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(6);
            var dayText = day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture);
            await SetClockAsync(office, day, "15:00");
            var parent = await SignedInAsync(ParentEmail);
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            var alerts = parent.GetByTestId("supply-alert").Filter(new() { HasText = $"Asked {dayText}," });
            await Assertions.Expect(alerts).ToHaveCountAsync(0);

            // On the tablet, an educator adds "diapers running low" to Maya's report.
            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Maya Santos" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Maya Santos" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Add an entry" }).ClickAsync();
            await tablet.GetByLabel("What", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Supply alert" });
            await tablet.GetByLabel("What to bring").SelectOptionAsync(new SelectOptionValue { Label = "Diapers" });
            await tablet.GetByLabel("Note (optional)").FillAsync("Running low, size 4.");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-text")).ToHaveTextAsync("Please bring diapers. Running low, size 4.");
            await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);

            // Right away, with no report sent: the alert is at the top of Maya's page.
            for (var tries = 0; tries < 15 && await alerts.CountAsync() == 0; tries++)
            {
                await Task.Delay(1000);
                await parent.ReloadAsync();
            }
            await Assertions.Expect(parent.GetByTestId("supply-alerts").GetByRole(AriaRole.Heading, new() { Name = "Supply alerts" })).ToBeVisibleAsync();
            await Assertions.Expect(alerts).ToHaveTextAsync(new Regex($"^Please bring diapers\\. Running low, size 4\\.\\s*Asked {Regex.Escape(dayText)}, 3:0\\d PM$"));
            await Assertions.Expect(parent.GetByTestId("report-days").GetByText(day.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture))).ToHaveCountAsync(0);

            // And by email.
            var email = Assert.Single(await OutboxAsync(), m => m.To == ParentEmail && m.Subject == "Supply alert for Maya" && m.Body.Contains($"on {dayText}.", StringComparison.Ordinal));
            Assert.Contains("Please bring diapers. Running low, size 4.", email.Body);
            // The test site has no public address set (Alaga:PublicBaseUrl), so the email says where to look instead of linking.
            Assert.EndsWith("You can also see it in Alaga, under My children.", email.Body);
            Assert.Null(email.Link);

            // The audit log names it.
            await office.GotoAsync(WebUrl("/app/audit"));
            await Assertions.Expect(office.GetByText("Supply alert sent: Maya Santos").First).ToBeVisibleAsync();
        }
        finally
        {
            await office.GotoAsync(WebUrl("/app/demo-clock"));
            var reset = office.GetByRole(AriaRole.Button, new() { Name = "Back to the real time" });
            if (await reset.CountAsync() > 0)
            {
                await reset.ClickAsync();
                await Assertions.Expect(office.GetByTestId("demo-clock-status")).ToHaveTextAsync("The clock shows the real time again.");
            }
        }
    }

    private async Task SetClockAsync(IPage office, DateOnly day, string time)
    {
        await office.GotoAsync(WebUrl("/app/demo-clock"));
        await office.GetByLabel("Date").FillAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await office.GetByLabel("Time").FillAsync(time);
        await office.GetByRole(AriaRole.Button, new() { Name = "Set the clock" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("demo-clock-status")).ToHaveTextAsync("Clock set.");
    }

    private async Task<List<OutboxMessage>> OutboxAsync()
    {
        using var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        return await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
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

    private async Task<IPage> RegisteredTabletAsync()
    {
        var page = await SignedInAsync(DirectorEmail);
        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Tablet name").FillAsync("Supply alert tablet");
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
