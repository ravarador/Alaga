using System.Globalization;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.4, task 2, in a real browser with the demo data: an educator takes a photo on the
/// tablet of the selected children who are checked in, sees that it won't be shared (Leo's family
/// declined photos in the demo data), finds it in each child's report, and removes it. The demo
/// clock puts the tablet on a day no other test uses; the clock is the whole test site's, so the
/// test puts it back.
/// </summary>
[Collection(AspireAppCollection.Name)]
public partial class ClassroomPhotoScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static readonly string TurnedPhoto = Path.Combine(AppContext.BaseDirectory, "TestData", "phone-photo-turned.jpg");

    private const string DirectorEmail = "director@demo.alaga.test";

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
    public async Task APhotoOfTheSelectedChildren_IsInEachReport_AndCanBeRemoved()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            // Ten days from now is after every other test's day (the latest is the checklist's,
            // the first weekday at least seven days on).
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(10);
            await SetClockAsync(office, day, "10:30");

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
            // In the demo data Leo's family declined photos; Maya's agreed.
            await Assertions.Expect(Row(tablet, "Leo Okafor").GetByTestId("no-photos")).ToBeVisibleAsync();
            await Assertions.Expect(Row(tablet, "Maya Santos").GetByTestId("no-photos")).ToHaveCountAsync(0);

            // Aria is selected too, but she isn't checked in, so she's left out of the photo.
            foreach (var name in new[] { "Maya Santos", "Leo Okafor", "Aria Chen" })
            {
                await tablet.GetByLabel($"Select {name}").CheckAsync();
            }
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Add a photo of selected" }).ClickAsync();
            var form = tablet.GetByTestId("photo-form");
            await Assertions.Expect(form.GetByTestId("photo-children")).ToContainTextAsync("Maya Santos");
            await Assertions.Expect(form.GetByTestId("photo-children")).ToContainTextAsync("Leo Okafor");
            await Assertions.Expect(form.GetByTestId("photo-children")).Not.ToContainTextAsync("Aria Chen");
            await Assertions.Expect(form.GetByTestId("photo-skipped")).ToHaveTextAsync("Not in the photo, because not checked in today: Aria Chen.");
            await Assertions.Expect(form.GetByTestId("photo-no-consent")).ToContainTextAsync("Leo Okafor has no photo consent: this photo won't be shared with any family.");

            await FileInputs.ChooseAsync(form.GetByLabel("Take or choose the photo"), TurnedPhoto);
            await Assertions.Expect(form.GetByTestId("photo-chosen")).ToHaveTextAsync("phone-photo-turned.jpg");
            await form.GetByLabel("Caption (optional)").FillAsync("Sand table");
            await form.GetByRole(AriaRole.Button, new() { Name = "Save the photo" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync(SavedMessage());
            await Assertions.Expect(tablet.GetByTestId("photo-form")).ToHaveCountAsync(0);

            // In Maya's report, with Leo, and the picture itself loads through its tablet link.
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Maya Santos" }).ClickAsync();
            var photo = tablet.GetByTestId("report-photo");
            await Assertions.Expect(photo).ToHaveCountAsync(1);
            await Assertions.Expect(photo.GetByTestId("report-photo-text")).ToHaveTextAsync("Sand table (with Leo Okafor)");
            await Assertions.Expect(photo.GetByTestId("photo-not-shared")).ToHaveTextAsync("Not shared: no photo consent for Leo Okafor");
            var image = photo.Locator("img");
            await Assertions.Expect(image).ToHaveAttributeAsync("alt", new Regex("^Photo at 10:30 AM of "));
            await tablet.WaitForFunctionAsync("img => img.complete && img.naturalWidth > 0", await image.ElementHandleAsync());
            // The phone's photo was turned on its side by its camera data: it's kept upright.
            var size = await image.EvaluateAsync<int[]>("img => [img.naturalWidth, img.naturalHeight]");
            Assert.True(size[1] > size[0], $"Expected an upright photo, got {size[0]}×{size[1]}.");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Close the report" }).ClickAsync();

            // And in Leo's, with Maya; not in Aria's, who has no report today.
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Leo Okafor" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-photo-text")).ToHaveTextAsync("Sand table (with Maya Santos)");
            await Assertions.Expect(tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Aria Chen" })).ToHaveCountAsync(0);

            // Taken by mistake: removed from Leo's report, it's gone from Maya's too.
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Remove the photo at 10:30 AM" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Yes, remove" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Photo removed.");
            await Assertions.Expect(tablet.GetByTestId("report-photo")).ToHaveCountAsync(0);
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Close the report" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Maya Santos" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-photo")).ToHaveCountAsync(0);

            // Both are in the audit log, under Liam on the tablet.
            await office.GotoAsync(WebUrl("/app/audit"));
            await Assertions.Expect(office.GetByText("Photo added").First).ToBeVisibleAsync();
            await Assertions.Expect(office.GetByText("Photo removed").First).ToBeVisibleAsync();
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

    /// <summary>The children are named in the room's order, which this test doesn't fix.</summary>
    [GeneratedRegex(@"^Photo saved for (Maya Santos, Leo Okafor|Leo Okafor, Maya Santos)\. It isn't shared with families: Leo Okafor has no photo consent\.$")]
    private static partial Regex SavedMessage();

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
        await page.GetByLabel("Tablet name").FillAsync("Photo tablet");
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

    private static ILocator Row(IPage page, string child) => page.GetByTestId("child-row").Filter(new() { HasText = child });

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
