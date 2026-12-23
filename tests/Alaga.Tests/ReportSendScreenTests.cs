using System.Globalization;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.3, task 4, in a real browser with the demo data: the 1.3 checklist's item "Set the
/// send time to 5:30 pm and move the demo clock past it; the parent login receives the report".
/// Maya's report gets an entry on the tablet in the morning; the director sets the send time and
/// moves the demo clock to the evening; the demo parent sees the report on their page, and the
/// email is in the development outbox. The clock and the send time are the whole test site's, so
/// the test always puts them back.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ReportSendScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task SetTheSendTimeTo530_MoveTheClockPastIt_AndTheParentReceivesTheReport()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            // Five days from now, a day no other test uses.
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(5);
            var dayText = day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture);
            await SetClockAsync(office, day, "09:00");

            // In the morning, Maya's report gets an entry on the tablet.
            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Maya Santos" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Maya Santos" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Add an entry" }).ClickAsync();
            await tablet.GetByLabel("What", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Mood" });
            await tablet.GetByLabel("Mood", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Happy" });
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-text")).ToHaveTextAsync("Mood: happy.");
            await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);

            // The director sets the send time to 5:30 pm.
            await office.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Daily reports" }).ClickAsync();
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            await Assertions.Expect(office.GetByRole(AriaRole.Heading, new() { Name = $"Today, {dayText}" })).ToBeVisibleAsync();
            var maya = office.GetByTestId("report-row").Filter(new() { HasText = "Maya Santos" });
            await Assertions.Expect(maya.GetByTestId("report-sent")).ToHaveTextAsync("Not sent");
            await office.GetByLabel("Send each day's reports at").FillAsync("17:30");
            await office.GetByRole(AriaRole.Button, new() { Name = "Save the send time" }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("reports-status")).ToHaveTextAsync("Send time saved: 5:30 PM.");
            await Assertions.Expect(office.GetByTestId("send-time-now")).ToHaveTextAsync(
                "Reports go to families at 5:30 PM each day, Eastern time.");
            var parent = await SignedInAsync(ParentEmail);
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            await Assertions.Expect(parent.GetByTestId("report-days").GetByText(day.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture))).ToHaveCountAsync(0);

            // The clock moves past 5:30 pm: the scheduled send goes.
            await SetClockAsync(office, day, "17:45");
            var link = parent.GetByTestId("report-days").GetByRole(AriaRole.Link, new() { Name = day.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture) });
            for (var tries = 0; tries < 30 && await link.CountAsync() == 0; tries++)
            {
                await Task.Delay(1000);
                await parent.ReloadAsync();
            }
            await link.ClickAsync();
            await Assertions.Expect(parent.GetByTestId("report-heading")).ToHaveTextAsync("Maya Santos's day");
            await Assertions.Expect(parent.GetByTestId("family-report-entry")).ToHaveTextAsync(new Regex("^9:0\\d AM\\s*Mood: happy\\.$"));

            var email = Assert.Single(await OutboxAsync(), m => m.To == ParentEmail && m.Subject == $"Maya's daily report for {dayText}");
            Assert.Contains("Mood: happy.", email.Body);

            await office.GotoAsync(WebUrl("/app/reports"));
            await Assertions.Expect(office.GetByTestId("report-row").Filter(new() { HasText = "Maya Santos" }).GetByTestId("report-sent"))
                .ToHaveTextAsync(new Regex("^5:4\\d PM, scheduled$"));
        }
        finally
        {
            await office.GotoAsync(WebUrl("/app/reports"));
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            var byHand = office.GetByRole(AriaRole.Button, new() { Name = "Send only by hand" });
            if (await byHand.CountAsync() > 0)
            {
                await byHand.ClickAsync();
                await Assertions.Expect(office.GetByTestId("reports-status")).ToHaveTextAsync("No send time now: reports go only when someone sends them.");
            }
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
        await page.GetByLabel("Tablet name").FillAsync("Report send tablet");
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
