using System.Globalization;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.4, task 4, in a real browser with the demo data: the 1.4 checklist's item "A parent
/// ... can like and comment". Maya's family agrees to photos; the tablet takes one of Maya; her
/// parent likes it and comments on it; the tablet shows both under the photo, and the audit log
/// lists them. The test sets Maya back to "Not shared" and the clock back to the real time.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class PhotoReactionScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static readonly string TurnedPhoto = Path.Combine(AppContext.BaseDirectory, "TestData", "phone-photo-turned.jpg");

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
    public async Task AParentLikesAndCommentsOnAPhoto_AndTheTabletShowsBoth()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            await RecordConsentAsync(office, "May be shared with the families of the children in them", "Demo Parent, on the enrolment form");

            // Twelve days from now: after every other test's day.
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(12);
            await SetClockAsync(office, day, "10:00");

            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Busy Bees" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Maya Santos" }).ClickAsync();
            await tablet.GetByLabel("Select Maya Santos").CheckAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Add a photo of selected" }).ClickAsync();
            var form = tablet.GetByTestId("photo-form");
            await form.GetByLabel("Take or choose the photo").SetInputFilesAsync(TurnedPhoto);
            await Assertions.Expect(form.GetByTestId("photo-chosen")).ToHaveTextAsync("phone-photo-turned.jpg");
            await form.GetByLabel("Caption (optional)").FillAsync("Story time");
            await form.GetByRole(AriaRole.Button, new() { Name = "Save the photo" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Photo saved for Maya Santos.");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Maya Santos" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-photo")).ToHaveCountAsync(1);
            await Assertions.Expect(tablet.GetByTestId("photo-like")).ToHaveCountAsync(0);

            // The parent likes it.
            var parent = await SignedInAsync(ParentEmail);
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            var photo = parent.GetByTestId("family-photo");
            await Assertions.Expect(photo.GetByTestId("family-photo-caption")).ToHaveTextAsync("Story time");
            var like = photo.GetByRole(AriaRole.Button, new() { Name = "Like Story time at" });
            await Assertions.Expect(like).ToHaveAttributeAsync("aria-pressed", "false");
            await like.ClickAsync();
            await Assertions.Expect(like).ToHaveAttributeAsync("aria-pressed", "true");
            await Assertions.Expect(like).ToHaveTextAsync("♥ Liked");
            await Assertions.Expect(photo.GetByTestId("family-photo-likes")).ToHaveTextAsync("Liked by you");

            // An empty comment is refused; then a comment.
            await photo.GetByRole(AriaRole.Button, new() { Name = "Send the comment" }).ClickAsync();
            await Assertions.Expect(photo.GetByTestId("family-photo-problem")).ToHaveTextAsync("Write a comment first.");
            await photo.GetByLabel("Comment").FillAsync("She loves this book!");
            await photo.GetByRole(AriaRole.Button, new() { Name = "Send the comment" }).ClickAsync();
            await Assertions.Expect(photo.GetByTestId("family-photo-comment")).ToContainTextAsync("You");
            await Assertions.Expect(photo.GetByTestId("family-photo-comment")).ToContainTextAsync("She loves this book!");
            await Assertions.Expect(photo.GetByTestId("family-photo-problem")).ToHaveCountAsync(0);
            await Assertions.Expect(photo.GetByText("Seen by the centre's staff and Maya Santos's family only.")).ToBeVisibleAsync();

            // The tablet, still open, shows both under the photo without a reload.
            await Assertions.Expect(tablet.GetByTestId("photo-like")).ToHaveTextAsync("♥ Demo Parent (Maya Santos's family) liked it");
            await Assertions.Expect(tablet.GetByTestId("photo-comment")).ToHaveTextAsync("💬 Demo Parent (Maya Santos's family): She loves this book!");

            // The parent takes the like back.
            await like.ClickAsync();
            await Assertions.Expect(like).ToHaveAttributeAsync("aria-pressed", "false");
            await Assertions.Expect(photo.GetByTestId("family-photo-likes")).ToHaveCountAsync(0);
            await Assertions.Expect(tablet.GetByTestId("photo-like")).ToHaveCountAsync(0);

            await office.GotoAsync(WebUrl("/app/audit"));
            await Assertions.Expect(office.GetByText("Photo liked: Maya Santos").First).ToBeVisibleAsync();
            await Assertions.Expect(office.GetByText("Photo comment: Maya Santos").First).ToBeVisibleAsync();
            await Assertions.Expect(office.GetByText("Photo like removed: Maya Santos").First).ToBeVisibleAsync();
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
            // After the clock is back: the latest answer is the one recorded last by the clock,
            // so an answer recorded days ahead would outrank the next test's.
            await RecordConsentAsync(office, "Not shared", "Test reset");
        }
    }

    private async Task RecordConsentAsync(IPage office, string answer, string givenBy)
    {
        await office.GotoAsync(WebUrl($"/app/children/{DemoData.Maya.Id}"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await office.GetByLabel(answer).CheckAsync();
        await office.GetByLabel("Who in the family answered, and how").FillAsync(givenBy);
        await office.GetByRole(AriaRole.Button, new() { Name = "Record the answer" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("child-status")).ToHaveTextAsync("Recorded the family's answer about photos.");
    }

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
        await page.GetByLabel("Tablet name").FillAsync("Reactions tablet");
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
