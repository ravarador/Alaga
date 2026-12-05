using System.Globalization;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.5, task 5: the 1.5 checklist in a real browser, with the demo data alone (no setting
/// up). (1) The parent opens the family app from its start page, signs in and lands on My children.
/// (2) They message the centre about Maya; the tablet in Busy Bees shows it and replies; both
/// sides see one conversation. (3) An announcement scheduled for 8:00 AM hasn't arrived at 7:59
/// and has at 8:01. (4) With photo emails turned off, a photo of Maya reaches the family's page
/// but not their inbox. The build plan's item "Watch today's timeline update while an educator
/// logs entries" is left out under the audit's re-cut (STATUS, 1.5). The demo clock puts the day
/// on one no other test uses, and the test puts it, and the parent's settings, back.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class FamilyAppChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static readonly string TurnedPhoto = Path.Combine(AppContext.BaseDirectory, "TestData", "phone-photo-turned.jpg");

    private const string DirectorEmail = "director@demo.alaga.test";

    private const string ParentEmail = "parent@demo.alaga.test";

    private const string PhotosChoice = "New photos of my child (at most one email an hour)";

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

    /// <summary>
    /// Nine days from now, or eight when the daily reports checklist test takes the ninth (it uses
    /// the first weekday a week or more away). Every other day up to 13 is another test's.
    /// </summary>
    private static DateOnly FreeDay()
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var reportsDay = today.AddDays(7);
        while (reportsDay.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            reportsDay = reportsDay.AddDays(1);
        }
        return reportsDay == today.AddDays(9) ? today.AddDays(8) : today.AddDays(9);
    }

    [Fact]
    public async Task TheMilestone15Checklist_WithTheDemoDataAlone()
    {
        var office = await SignedInAsync(DirectorEmail);
        IPage? parent = null;
        try
        {
            var day = FreeDay();

            // (1) The app from the home screen opens at its start page: sign in, then My children.
            parent = await (await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true })).NewPageAsync();
            await parent.GotoAsync(WebUrl("/app/start"));
            await parent.WaitForURLAsync(url => url.Contains("/signin?ReturnUrl=%2Fapp%2Fstart", StringComparison.Ordinal));
            await Assertions.Expect(parent.Locator("link[rel=manifest]")).ToHaveAttributeAsync("href", "app.webmanifest");
            await parent.GetByLabel("Email").FillAsync(ParentEmail);
            await parent.GetByLabel("Password").FillAsync(DemoData.Password);
            await parent.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
            await parent.WaitForURLAsync(WebUrl("/app/family"));
            await Assertions.Expect(parent.GetByTestId("family-child-name")).ToHaveTextAsync(["Maya Santos"]);

            // (2) The parent writes about Maya; the Busy Bees tablet shows it and replies. At the real time, so
            // the conversation's order stays as other tests expect.
            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Busy Bees").ClickAsync();
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            await parent.GetByTestId("family-messages-link").ClickAsync();
            await parent.GetByLabel(new Regex("^Write to ")).FillAsync("Maya has a doctor's visit at 3; her grandmother picks her up at 2:30.");
            await parent.GetByRole(AriaRole.Button, new() { Name = "Send", Exact = true }).ClickAsync();
            await Assertions.Expect(parent.GetByTestId("family-message").Last).ToContainTextAsync("doctor's visit at 3");

            var unread = tablet.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Messages for Maya Santos \\(\\d+ new\\)$") });
            await Assertions.Expect(unread).ToBeVisibleAsync();
            await unread.ClickAsync();
            var panel = tablet.GetByTestId("messages");
            await Assertions.Expect(panel.GetByTestId("message-text").Last).ToHaveTextAsync("Maya has a doctor's visit at 3; her grandmother picks her up at 2:30.");
            await panel.GetByLabel("Reply to Maya Santos's family").FillAsync("Thanks, we'll have her ready at 2:30.");
            await panel.GetByRole(AriaRole.Button, new() { Name = "Send the reply" }).ClickAsync();
            await Assertions.Expect(panel.GetByTestId("message-text").Last).ToHaveTextAsync("Thanks, we'll have her ready at 2:30.");
            await parent.ReloadAsync();
            var conversation = parent.GetByTestId("family-message");
            await Assertions.Expect(conversation.Nth(-2)).ToContainTextAsync("doctor's visit at 3");
            await Assertions.Expect(conversation.Last).ToContainTextAsync("Liam Fraser, ");
            await Assertions.Expect(conversation.Last).ToContainTextAsync("Thanks, we'll have her ready at 2:30.");
            await panel.GetByRole(AriaRole.Button, new() { Name = "Close the messages" }).ClickAsync();

            // (3) An announcement for 8:00 AM tomorrow (the page offers it).
            await SetClockAsync(office, day.AddDays(-1), "16:00");
            await office.GotoAsync(WebUrl("/app/announcements"));
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            await office.GetByLabel("Title", new() { Exact = true }).FillAsync("Library visit");
            await office.GetByLabel("Announcement", new() { Exact = true }).FillAsync("The children visit the library on Friday morning.");
            await office.GetByLabel("At a set time").CheckAsync();
            await Assertions.Expect(office.GetByLabel("Day", new() { Exact = true })).ToHaveValueAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await Assertions.Expect(office.GetByLabel("Time", new() { Exact = true })).ToHaveValueAsync("08:00");
            await office.GetByRole(AriaRole.Button, new() { Name = "Schedule the announcement" }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("announcements-status")).ToContainTextAsync("at 8:00 AM.");

            var library = parent.GetByTestId("family-announcement").Filter(new() { HasText = "Library visit" });
            await SetClockAsync(office, day, "07:59");
            await parent.GotoAsync(WebUrl("/app/family"));
            await Assertions.Expect(parent.GetByTestId("family-child-name")).ToHaveTextAsync(["Maya Santos"]);
            await Assertions.Expect(library).ToHaveCountAsync(0);
            await SetClockAsync(office, day, "08:01");
            for (var i = 0; i < 30 && await library.CountAsync() == 0; i++)
            {
                await Task.Delay(1000);
                await parent.ReloadAsync();
            }
            await Assertions.Expect(library.GetByTestId("family-announcement-text")).ToHaveTextAsync("The children visit the library on Friday morning.");

            // (4) Photo emails off; a photo of Maya reaches her page, and the send records it without an email.
            await SetPhotoEmailsAsync(parent, on: false);
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Busy Bees" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Maya Santos" }).ClickAsync();
            // As an educator would, wait until the check-in shows as saved before choosing her for a
            // photo: chosen in the moment before, the photo was refused now and then in the full suite
            // ("None of the selected children is checked in today"). Ravni to check on a real tablet.
            await Assertions.Expect(tablet.GetByRole(AriaRole.Button, new() { Name = "Check out Maya Santos" })).ToBeVisibleAsync();
            await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);
            await tablet.GetByLabel("Select Maya Santos").SetCheckedAsync(true);
            await Assertions.Expect(tablet.GetByTestId("selected-count")).ToHaveTextAsync("1 selected");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Add a photo of selected" }).ClickAsync();
            var form = tablet.GetByTestId("photo-form");
            await ChoosePhotoAsync(form);
            await form.GetByLabel("Caption (optional)").FillAsync("Library books");
            await form.GetByRole(AriaRole.Button, new() { Name = "Save the photo" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("room-message")).ToContainTextAsync("Photo saved for");
            var photoEmails = (await OutboxAsync()).Count(m => m.To == ParentEmail && m.Subject.EndsWith(" of Maya", StringComparison.Ordinal));

            await SetClockAsync(office, day, "08:20");
            // The entry the send makes on this day (its time follows the demo clock).
            var notEmailed = office.GetByTestId("audit-line")
                .Filter(new() { Has = office.Locator($"time[datetime^='{day:yyyy-MM-dd}']") })
                .Filter(new() { HasText = "Photo update for the family: Maya Santos" })
                .Filter(new() { HasText = "Not emailed" });
            await office.GotoAsync(WebUrl("/app/audit"));
            for (var i = 0; i < 30 && await notEmailed.CountAsync() == 0; i++)
            {
                await Task.Delay(1000);
                await office.ReloadAsync();
            }
            await Assertions.Expect(notEmailed).ToHaveCountAsync(1);
            Assert.Equal(photoEmails, (await OutboxAsync()).Count(m => m.To == ParentEmail && m.Subject.EndsWith(" of Maya", StringComparison.Ordinal)));
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            await Assertions.Expect(parent.GetByTestId("family-photo").Filter(new() { HasText = "Library books" })).ToHaveCountAsync(1);
        }
        finally
        {
            if (parent is not null)
            {
                await SetPhotoEmailsAsync(parent, on: true);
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

    /// <summary>The parent turns photo emails on or off on their email settings page.</summary>
    private async Task SetPhotoEmailsAsync(IPage parent, bool on)
    {
        await parent.GotoAsync(WebUrl("/app/family/email"));
        await parent.GetByLabel(PhotosChoice, new() { Exact = true }).SetCheckedAsync(on);
        await parent.GetByRole(AriaRole.Button, new() { Name = "Save the settings" }).ClickAsync();
        await Assertions.Expect(parent.GetByTestId("email-settings-status")).ToHaveTextAsync("Your email settings are saved.");
        if (on)
        {
            await Assertions.Expect(parent.GetByLabel(PhotosChoice, new() { Exact = true })).ToBeCheckedAsync();
        }
        else
        {
            await Assertions.Expect(parent.GetByLabel(PhotosChoice, new() { Exact = true })).Not.ToBeCheckedAsync();
        }
    }

    /// <summary>
    /// Chooses the photo file. Blazor's InputFile starts listening to its input only after its first
    /// render (OnAfterRenderAsync calls InputFileInterop.Init: source.dot.net, Forms/InputFile.cs), a
    /// server round trip after the input appears, so a file set at once can go unseen. A person
    /// can't choose a file that fast; the test chooses again when the choice doesn't show (at most
    /// three times).
    /// </summary>
    private static async Task ChoosePhotoAsync(ILocator form)
    {
        var chosen = form.GetByTestId("photo-chosen");
        for (var i = 0; i < 3 && await chosen.CountAsync() == 0; i++)
        {
            await form.GetByLabel("Take or choose the photo").SetInputFilesAsync(TurnedPhoto);
            try
            {
                await chosen.WaitForAsync(new() { Timeout = 3000 });
            }
            catch (TimeoutException)
            {
                // Not taken up: choose it again.
            }
        }
        await Assertions.Expect(chosen).ToHaveTextAsync("phone-photo-turned.jpg");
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

    /// <summary>The director registers a new browser as a tablet at the demo centre; it shows the lock screen.</summary>
    private async Task<IPage> RegisteredTabletAsync()
    {
        var page = await SignedInAsync(DirectorEmail);
        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Tablet name").FillAsync("1.5 checklist tablet");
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
