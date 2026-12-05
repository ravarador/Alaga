using System.Globalization;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.5, task 3, in a real browser with the demo data: the 1.5 checklist's item "Turn off
/// email for photo updates; they stop". The parent turns photo emails off on their email settings
/// page; a photo of Maya is taken on the tablet; once it has settled, the send records it for the
/// family without an email. Turned back on, the next photo is emailed. The demo clock puts the day
/// tomorrow, which no other test uses, and the test puts it back to the real time.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class FamilyEmailSettingsScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static readonly string TurnedPhoto = Path.Combine(AppContext.BaseDirectory, "TestData", "phone-photo-turned.jpg");

    private const string DirectorEmail = "director@demo.alaga.test";

    private const string ParentEmail = "parent@demo.alaga.test";

    private const string PhotosChoice = "New photos of my child (at most one email an hour)";

    private static readonly Regex PhotoEmail = new("^(A new photo|\\d+ new photos) of Maya$");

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
    public async Task TurningOffPhotoEmails_StopsThem_AndTurningThemOn_BringsThemBack()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(1);
            await SetClockAsync(office, day, "10:00");

            // The parent finds the settings from My children: everything is on, and supply alerts always come.
            var parent = await SignedInAsync(ParentEmail);
            await parent.GotoAsync(WebUrl("/app/family"));
            await parent.GetByTestId("family-email-settings-link").ClickAsync();
            await parent.WaitForURLAsync(WebUrl("/app/family/email"));
            await Assertions.Expect(parent.GetByTestId("email-settings-address")).ToContainTextAsync($"Emails go to {ParentEmail}.");
            foreach (var choice in new[] { "Daily reports", "Replies from the centre to my messages", "Announcements", PhotosChoice })
            {
                await Assertions.Expect(parent.GetByLabel(choice, new() { Exact = true })).ToBeCheckedAsync();
            }
            await Assertions.Expect(parent.GetByTestId("email-settings-always")).ToContainTextAsync("Supply alerts");

            // Photo emails off.
            await parent.GetByLabel(PhotosChoice, new() { Exact = true }).UncheckAsync();
            await parent.GetByRole(AriaRole.Button, new() { Name = "Save the settings" }).ClickAsync();
            await Assertions.Expect(parent.GetByTestId("email-settings-status")).ToHaveTextAsync("Your email settings are saved.");
            await Assertions.Expect(parent.GetByLabel(PhotosChoice, new() { Exact = true })).Not.ToBeCheckedAsync();
            await Assertions.Expect(parent.GetByLabel("Daily reports", new() { Exact = true })).ToBeCheckedAsync();

            // A photo of Maya on the tablet; ten minutes on, the send has told her family, without an email.
            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Busy Bees" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Maya Santos" }).ClickAsync();
            await TakePhotoAsync(tablet, "Finger painting");
            var emailsBefore = (await OutboxAsync()).Count(m => m.To == ParentEmail && PhotoEmail.IsMatch(m.Subject));

            await SetClockAsync(office, day, "10:10");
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
            Assert.Equal(emailsBefore, (await OutboxAsync()).Count(m => m.To == ParentEmail && PhotoEmail.IsMatch(m.Subject)));
            // The parent's change is in the log too.
            await Assertions.Expect(office.GetByTestId("audit-line").Filter(new() { HasText = "Photo emails: on → off" }).First).ToBeVisibleAsync();

            // Back on: the next photo, an hour after the last send, comes by email.
            await parent.GetByLabel(PhotosChoice, new() { Exact = true }).CheckAsync();
            await parent.GetByRole(AriaRole.Button, new() { Name = "Save the settings" }).ClickAsync();
            await Assertions.Expect(parent.GetByTestId("email-settings-status")).ToHaveTextAsync("Your email settings are saved.");
            await Assertions.Expect(parent.GetByLabel(PhotosChoice, new() { Exact = true })).ToBeCheckedAsync();
            await TakePhotoAsync(tablet, "Story time");
            await SetClockAsync(office, day, "11:20");
            List<OutboxMessage> emailed = [];
            for (var i = 0; i < 30; i++)
            {
                emailed = (await OutboxAsync()).Where(m => m.To == ParentEmail && PhotoEmail.IsMatch(m.Subject)).ToList();
                if (emailed.Count > emailsBefore)
                {
                    break;
                }
                await Task.Delay(1000);
            }
            Assert.Equal(emailsBefore + 1, emailed.Count);
            var email = emailed[0];
            Assert.Contains("Sunrise Main Street shared", email.Body, StringComparison.Ordinal);
            Assert.Contains("open Email settings from My children", email.Body, StringComparison.Ordinal);
            // The test app has no public address set, so the email names the page instead of linking it
            // (the link is checked in FamilyEmailSettingsDatabaseTests).
            Assert.Contains("on Maya's page in Alaga", email.Body, StringComparison.Ordinal);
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

    /// <summary>Takes a photo of Maya alone.</summary>
    private static async Task TakePhotoAsync(IPage tablet, string caption)
    {
        await tablet.GetByLabel("Select Maya Santos").SetCheckedAsync(true);
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Add a photo of selected" }).ClickAsync();
        var form = tablet.GetByTestId("photo-form");
        await ChoosePhotoAsync(form);
        await form.GetByLabel("Caption (optional)").FillAsync(caption);
        await form.GetByRole(AriaRole.Button, new() { Name = "Save the photo" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("photo-form")).ToHaveCountAsync(0);
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToContainTextAsync("Photo saved for");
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
        await page.GetByLabel("Tablet name").FillAsync("Email settings tablet");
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
