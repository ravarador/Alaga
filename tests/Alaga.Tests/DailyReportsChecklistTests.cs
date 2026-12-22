using System.Globalization;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.3, task 6: the whole 1.3 checklist walked through in a real browser with the demo
/// data alone and the sample menu file, in the order "Waiting on Ravni" in STATUS gives it:
/// upload this week's menu; on the tablet, a nap for 5 toddlers at once and lunch from the menu;
/// a "diapers running low" alert that reaches the parent right away; one child's wake time changed;
/// the send time set to 5:30 PM and the demo clock moved past it, and the parent has the report.
/// Each item also has its own test; this one shows the demo data is enough. The demo clock and the
/// send time are the whole test site's, so the test always puts them back.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class DailyReportsChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static readonly string SampleMenuPath = Path.Combine(AppContext.BaseDirectory, "TestData", "sample-menu-week.csv");

    /// <summary>The sample menu's lunches, Monday to Friday.</summary>
    private static readonly Dictionary<DayOfWeek, string> SampleLunch = new()
    {
        [DayOfWeek.Monday] = "Chicken and vegetable soup, bread roll",
        [DayOfWeek.Tuesday] = "Pasta with tomato sauce, green beans",
        [DayOfWeek.Wednesday] = "Rice with lentil curry, cucumber",
        [DayOfWeek.Thursday] = "Fish cakes, mashed potato and peas",
        [DayOfWeek.Friday] = "Bean and cheese quesadilla, salsa, corn",
    };

    private static readonly string[] Napping = ["Maya Santos", "Leo Okafor", "Aria Chen", "Olivia Martin", "Kai Nakamura"];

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
    public async Task TheMilestone13Checklist_WithTheDemoDataAlone()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            // The first weekday at least a week from now: no other test uses it, and the sample
            // menu has a lunch on it.
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(7);
            while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                day = day.AddDays(1);
            }
            var lunch = SampleLunch[day.DayOfWeek];
            var dayText = day.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture);
            await SetClockAsync(office, day, "12:00");

            // 1. Upload this week's menu (the sample file).
            await office.GotoAsync(WebUrl("/app/menus"));
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            await Assertions.Expect(office.GetByTestId("menu-week")).ToContainTextAsync("(this week)");
            await office.GetByLabel("Choose the file").SetInputFilesAsync(SampleMenuPath);
            await Assertions.Expect(office.GetByTestId("menu-status")).ToHaveTextAsync(
                "sample-menu-week.csv filled in 15 meals. Check the table, then save the menu.");
            await office.GetByRole(AriaRole.Button, new() { Name = "Save the menu" }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("menu-status")).ToHaveTextAsync(
                "Menu saved. The classroom tablets show today's menu when a meal is added.");

            // 2. On a tablet, Liam checks in 5 toddlers and logs a nap for all 5 at once.
            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Busy Bees" }).ClickAsync();
            foreach (var name in Napping)
            {
                await tablet.GetByRole(AriaRole.Button, new() { Name = $"Check in {name}" }).ClickAsync();
            }
            await Assertions.Expect(Tab(tablet, "Busy Bees").GetByTestId("room-count")).ToHaveTextAsync("5");
            foreach (var name in Napping)
            {
                await tablet.GetByLabel($"Select {name}").CheckAsync();
            }
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Add to the report of selected" }).ClickAsync();
            await tablet.GetByLabel("What", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Nap" });
            await tablet.GetByLabel("Fell asleep").FillAsync("11:45");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Save for 5 children" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Added to the report (nap): 5 children.");
            await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);

            // 3. Lunch for Maya pre-fills from the menu; Liam picks only how much she ate.
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Maya Santos" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Add an entry" }).ClickAsync();
            await Assertions.Expect(tablet.GetByLabel("Which meal")).ToHaveValueAsync("Lunch");
            await Assertions.Expect(tablet.GetByLabel("Food (optional)")).ToHaveValueAsync(lunch);
            await tablet.GetByLabel("How much was eaten").SelectOptionAsync(new SelectOptionValue { Label = "Most" });
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);

            // 4. "Diapers running low": the parent has it right away, on Maya's page and by email.
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Add an entry" }).ClickAsync();
            await tablet.GetByLabel("What", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Supply alert" });
            await tablet.GetByLabel("What to bring").SelectOptionAsync(new SelectOptionValue { Label = "Diapers" });
            await tablet.GetByLabel("Note (optional)").FillAsync("Running low.");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);
            var parent = await SignedInAsync(ParentEmail);
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            var alert = parent.GetByTestId("supply-alert").Filter(new() { HasText = $"Asked {day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture)}," });
            for (var tries = 0; tries < 15 && await alert.CountAsync() == 0; tries++)
            {
                await Task.Delay(1000);
                await parent.ReloadAsync();
            }
            await Assertions.Expect(alert).ToContainTextAsync("Please bring diapers. Running low.");

            // 5. Two hours on, Maya wakes at 1:30: her wake time is changed; the others sleep on.
            await SetClockAsync(office, day, "14:00");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Change the nap at 11:45 AM" }).ClickAsync();
            await tablet.GetByLabel("Woke").FillAsync("13:30");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Save the change" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-text").First).ToHaveTextAsync("Napped 11:45 AM to 1:30 PM (1 h 45 min).");
            await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Close the report" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Leo Okafor" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-text")).ToHaveTextAsync("Asleep since 11:45 AM.");

            // 6. The send time is 5:30 PM; the clock moves past it; the parent has the report.
            await office.GotoAsync(WebUrl("/app/reports"));
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            await office.GetByLabel("Send each day's reports at").FillAsync("17:30");
            await office.GetByRole(AriaRole.Button, new() { Name = "Save the send time" }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("reports-status")).ToHaveTextAsync("Send time saved: 5:30 PM.");
            await SetClockAsync(office, day, "17:45");
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            var link = parent.GetByTestId("report-days").GetByRole(AriaRole.Link, new() { Name = dayText });
            for (var tries = 0; tries < 30 && await link.CountAsync() == 0; tries++)
            {
                await Task.Delay(1000);
                await parent.ReloadAsync();
            }
            await link.ClickAsync();
            await Assertions.Expect(parent.GetByTestId("family-report-entry")).ToHaveTextAsync(
            [
                new Regex("^11:45 AM\\s*Napped 11:45 AM to 1:30 PM \\(1 h 45 min\\)\\.$"),
                new Regex($"^12:0\\d PM\\s*Lunch: {Regex.Escape(lunch)}\\. Ate most\\.$"),
                new Regex("^12:0\\d PM\\s*Please bring diapers\\. Running low\\.$"),
            ]);
            var outbox = await OutboxAsync();
            Assert.Single(outbox, m => m.To == ParentEmail && m.Subject == $"Maya's daily report for {day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture)}");
        }
        finally
        {
            await office.GotoAsync(WebUrl("/app/reports"));
            // A click before the page is live does nothing, so wait for that as step 6 does.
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
        await page.GetByLabel("Tablet name").FillAsync("Checklist 1.3 tablet");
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
