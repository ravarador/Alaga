using System.Globalization;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.4, task 3, in a real browser with the demo data: the 1.4 checklist's items "A parent
/// sees only photos that include their child" and "A copied photo link stops working once it
/// expires". Maya's family agrees to photos; Leo's hasn't answered. On the tablet, a photo of Maya
/// alone and one of Maya with Leo; Maya's parent sees only the first, on her page and in the sent
/// report. The link fails for the director and, once the demo clock passes 15 minutes, for the
/// parent too. The test sets Maya back to "Not shared" and the clock back to the real time.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class FamilyPhotoScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task AParentSeesOnlyPhotosOfTheirChildThatEveryChildInItConsentsTo_ThroughLinksThatExpire()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            await RecordConsentAsync(office, "May be shared with the families of the children in them", "Demo Parent, on the enrolment form");

            // Eleven days from now: after every other test's day.
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(11);
            await SetClockAsync(office, day, "11:00");

            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Busy Bees" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("staff-in-room")).ToContainTextAsync("Liam Fraser");
            foreach (var name in new[] { "Maya Santos", "Leo Okafor" })
            {
                await tablet.GetByRole(AriaRole.Button, new() { Name = $"Check in {name}" }).ClickAsync();
            }
            await Assertions.Expect(Tab(tablet, "Busy Bees").GetByTestId("room-count")).ToHaveTextAsync("2");

            await TakePhotoAsync(tablet, ["Maya Santos"], "Painting", "Photo saved for Maya Santos.");
            await TakePhotoAsync(tablet, ["Maya Santos", "Leo Okafor"], "Snack time", null);

            // A report entry, so the day's report can be sent.
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Maya Santos" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-photo")).ToHaveCountAsync(2);
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Add an entry" }).ClickAsync();
            await tablet.GetByLabel("What", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Mood" });
            await tablet.GetByLabel("Mood", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Happy" });
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-text")).ToHaveTextAsync("Mood: happy.");
            await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);

            // Maya's page: the photo of her alone, not the one with Leo, whose family hasn't answered.
            var parent = await SignedInAsync(ParentEmail);
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            var photo = parent.GetByTestId("family-photo");
            await Assertions.Expect(photo).ToHaveCountAsync(1);
            await Assertions.Expect(photo.GetByTestId("family-photo-caption")).ToHaveTextAsync("Painting");
            await Assertions.Expect(photo.GetByTestId("family-photo-time")).ToHaveTextAsync(
                $"{day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture)}, 11:00 AM");
            await Assertions.Expect(parent.GetByText("Snack time")).ToHaveCountAsync(0);
            var image = photo.Locator("img");
            await parent.WaitForFunctionAsync("img => img.complete && img.naturalWidth > 0", await image.ElementHandleAsync());
            var link = WebUrl("/" + await image.GetAttributeAsync("src"));

            // The link works for the parent, and for nobody else.
            Assert.Equal(200, (await parent.Context.APIRequest.GetAsync(link)).Status);
            Assert.Equal(404, (await office.Context.APIRequest.GetAsync(link)).Status);

            // The director sends Maya's report by hand: the parent's report has the entry and the same photo.
            await office.GotoAsync(WebUrl("/app/reports"));
            await office.GetByRole(AriaRole.Button, new() { Name = "Send Maya Santos's report" }).ClickAsync();
            await Assertions.Expect(office.GetByTestId("report-row").Filter(new() { HasText = "Maya Santos" }).GetByTestId("report-sent"))
                .ToHaveTextAsync("11:00 AM");
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}/reports/{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"));
            await Assertions.Expect(parent.GetByTestId("family-report-entry")).ToContainTextAsync("Mood: happy.");
            await Assertions.Expect(parent.GetByTestId("family-photo")).ToHaveCountAsync(1);
            await Assertions.Expect(parent.GetByTestId("family-photo-caption")).ToHaveTextAsync("Painting");
            await Assertions.Expect(parent.GetByTestId("family-photo-time")).ToHaveTextAsync("11:00 AM");

            // Twenty minutes on, the copied link no longer works, even for the parent; the page makes a new one.
            await SetClockAsync(office, day, "11:20");
            Assert.Equal(404, (await parent.Context.APIRequest.GetAsync(link)).Status);
            await parent.ReloadAsync();
            var fresh = WebUrl("/" + await parent.GetByTestId("family-photo").Locator("img").GetAttributeAsync("src"));
            Assert.NotEqual(link, fresh);
            Assert.Equal(200, (await parent.Context.APIRequest.GetAsync(fresh)).Status);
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

    /// <summary>Selects exactly <paramref name="children"/>, then takes a photo of them.</summary>
    private static async Task TakePhotoAsync(IPage tablet, string[] children, string caption, string? message)
    {
        foreach (var name in new[] { "Maya Santos", "Leo Okafor" })
        {
            await tablet.GetByLabel($"Select {name}").SetCheckedAsync(children.Contains(name));
        }
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Add a photo of selected" }).ClickAsync();
        var form = tablet.GetByTestId("photo-form");
        await form.GetByLabel("Take or choose the photo").SetInputFilesAsync(TurnedPhoto);
        await Assertions.Expect(form.GetByTestId("photo-chosen")).ToHaveTextAsync("phone-photo-turned.jpg");
        await form.GetByLabel("Caption (optional)").FillAsync(caption);
        await form.GetByRole(AriaRole.Button, new() { Name = "Save the photo" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("photo-form")).ToHaveCountAsync(0);
        if (message is not null)
        {
            await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync(message);
        }
        else
        {
            await Assertions.Expect(tablet.GetByTestId("room-message")).ToContainTextAsync("It isn't shared with families: Leo Okafor has no photo consent.");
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
        await page.GetByLabel("Tablet name").FillAsync("Family photo tablet");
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
