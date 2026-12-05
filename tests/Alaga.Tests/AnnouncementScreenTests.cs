using System.Globalization;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.5, task 2, in a real browser with the demo data: the 1.5 checklist's item "Schedule
/// an announcement for 8:00 am; with the demo clock past it, it has arrived". The director also
/// sends one to a room now, and cancels one. The test puts the clock back to the real time.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AnnouncementScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task AnAnnouncementFor8AM_HasArrived_OnceTheDemoClockIsPastIt()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            // Thirteen days from now, as the 1.4 checklist test: further, and the sign-in cookies (14 days) would have run out.
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(13);
            var dayText = day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture);
            await SetClockAsync(office, day.AddDays(-1), "16:00");

            await office.GotoAsync(WebUrl("/app/announcements"));
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            // The 1.5 checklist test writes announcements here too, so this checks the empty list at
            // the second organisation's centre, which no test writes to.
            var maple = await SignedInAsync(DemoData.SecondOrganisationLogins[0].Email);
            await maple.GotoAsync(WebUrl("/app/announcements"));
            await Assertions.Expect(maple.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            await Assertions.Expect(maple.GetByTestId("no-announcements")).ToBeVisibleAsync();
            await Assertions.Expect(office.GetByTestId("announcement").Filter(new() { HasText = "Picture day" })).ToHaveCountAsync(0);

            // An empty one is refused.
            await office.GetByRole(AriaRole.Button, new() { Name = "Send the announcement now" }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("announcements-error")).ToHaveTextAsync("Give the announcement a title.");

            // Picture day, for 8:00 AM tomorrow (the page offers tomorrow at 8:00 AM).
            await office.GetByLabel("Title", new() { Exact = true }).FillAsync("Picture day");
            await office.GetByLabel("Announcement", new() { Exact = true }).FillAsync("Photographers visit at 9. Dress your child for photos.");
            await office.GetByLabel("At a set time").CheckAsync();
            await Assertions.Expect(office.GetByLabel("Day", new() { Exact = true })).ToHaveValueAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await Assertions.Expect(office.GetByLabel("Time", new() { Exact = true })).ToHaveValueAsync("08:00");
            await office.GetByRole(AriaRole.Button, new() { Name = "Schedule the announcement" }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("announcements-status")).ToHaveTextAsync($"Scheduled for {dayText} at 8:00 AM.");
            var picture = office.GetByTestId("announcement").Filter(new() { HasText = "Picture day" });
            await Assertions.Expect(picture.GetByTestId("announcement-state")).ToHaveTextAsync($"To every family, at {dayText} at 8:00 AM. Written by Demo Director.");

            // One more, cancelled.
            await office.GetByLabel("Title", new() { Exact = true }).FillAsync("Not this one");
            await office.GetByLabel("Announcement", new() { Exact = true }).FillAsync("Written by mistake.");
            await office.GetByRole(AriaRole.Button, new() { Name = "Schedule the announcement" }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("announcement").Filter(new() { HasText = "Not this one" })).ToHaveCountAsync(1);
            await office.GetByRole(AriaRole.Button, new() { Name = "Cancel Not this one" }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("announcements-status")).ToHaveTextAsync("Cancelled \"Not this one\".");
            await Assertions.Expect(office.GetByTestId("announcement").Filter(new() { HasText = "Not this one" }).GetByTestId("announcement-state"))
                .ToContainTextAsync("Cancelled by Demo Director");

            // At 7:59 AM it hasn't gone.
            var parent = await SignedInAsync(ParentEmail);
            await SetClockAsync(office, day, "07:59");
            await parent.GotoAsync(WebUrl("/app/family"));
            await Assertions.Expect(parent.GetByTestId("family-announcement").Filter(new() { HasText = "Picture day" })).ToHaveCountAsync(0);

            // Past 8:00 AM it has arrived: on My children, on Maya's page and by email. The cancelled one never does.
            await SetClockAsync(office, day, "08:01");
            var arrived = parent.GetByTestId("family-announcement").Filter(new() { HasText = "Picture day" });
            for (var i = 0; i < 30 && await arrived.CountAsync() == 0; i++)
            {
                await Task.Delay(1000);
                await parent.ReloadAsync();
            }
            await Assertions.Expect(arrived.GetByTestId("family-announcement-text")).ToHaveTextAsync("Photographers visit at 9. Dress your child for photos.");
            await Assertions.Expect(arrived).ToContainTextAsync($"Demo Director, Sunrise Main Street · {dayText}, 8:0");
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            await Assertions.Expect(parent.GetByTestId("family-announcement-title").Filter(new() { HasText = "Picture day" })).ToHaveCountAsync(1);
            await Assertions.Expect(parent.GetByTestId("family-announcement").Filter(new() { HasText = "Not this one" })).ToHaveCountAsync(0);
            var email = Assert.Single(await OutboxAsync(), m => m.To == ParentEmail && m.Subject == "Sunrise Main Street: Picture day");
            Assert.StartsWith("Demo Director at Sunrise Main Street sent this to every family at the centre:", email.Body);

            // The office shows it sent, with how many families it reached.
            await office.GotoAsync(WebUrl("/app/announcements"));
            // Interactive first: a choice made on the prerendered page is put back when Blazor starts.
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            await Assertions.Expect(picture.GetByTestId("announcement-state")).ToHaveTextAsync(
                new Regex($"^Sent to every family on {Regex.Escape(dayText)} at 8:0\\d AM by Demo Director: \\d+ children's families, \\d+ emails?\\.$"));
            await Assertions.Expect(office.GetByRole(AriaRole.Button, new() { Name = "Cancel Picture day" })).ToHaveCountAsync(0);

            // One to a room, now: only that room's families.
            await office.GetByLabel("To", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "The families in Tiny Steps" });
            await office.GetByLabel("Title", new() { Exact = true }).FillAsync("Tiny Steps pyjama day");
            await office.GetByLabel("Announcement", new() { Exact = true }).FillAsync("Friday is pyjama day.");
            await office.GetByRole(AriaRole.Button, new() { Name = "Send the announcement now" }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("announcements-status")).ToHaveTextAsync(new Regex("^Sent, with \\d+ emails?\\.$"));
            await parent.GotoAsync(WebUrl("/app/family"));
            await Assertions.Expect(parent.GetByTestId("family-announcement").Filter(new() { HasText = "Picture day" })).ToHaveCountAsync(1);
            // Maya is in Busy Bees, so her family doesn't get Tiny Steps' announcement.
            await Assertions.Expect(parent.GetByTestId("family-announcement").Filter(new() { HasText = "pyjama" })).ToHaveCountAsync(0);

            await office.GotoAsync(WebUrl("/app/audit"));
            await Assertions.Expect(office.GetByText("Announcement written: Picture day").First).ToBeVisibleAsync();
            await Assertions.Expect(office.GetByText("Announcement sent: Picture day").First).ToBeVisibleAsync();
            await Assertions.Expect(office.GetByText("Announcement cancelled: Not this one").First).ToBeVisibleAsync();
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

    private async Task<List<OutboxMessage>> OutboxAsync()
    {
        using var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        return await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
    }

    private sealed record OutboxMessage(string To, string Subject, string Body, string? Link);

    private async Task SetClockAsync(IPage office, DateOnly day, string time)
    {
        await office.GotoAsync(WebUrl("/app/demo-clock"));
        await office.GetByLabel("Date").FillAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await office.GetByLabel("Time").FillAsync(time);
        await office.GetByRole(AriaRole.Button, new() { Name = "Set the clock" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("demo-clock-status")).ToHaveTextAsync("Clock set.");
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
