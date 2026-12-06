using System.Globalization;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.4, task 5: the whole 1.4 checklist in a real browser, with the demo data alone (no
/// setting up): Maya, Aria and Olivia's families agreed to photos, Leo's declined. (1) A photo
/// tagged with 3 children appears in each child's report. (2) A photo with Leo isn't shared.
/// (3) Maya's parent sees only photos with Maya in them, and likes and comments. (4) A copied photo
/// link stops working once it expires. The demo clock puts the tablet on a day no other test uses.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class PhotosChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static readonly string TurnedPhoto = Path.Combine(AppContext.BaseDirectory, "TestData", "phone-photo-turned.jpg");

    private const string DirectorEmail = "director@demo.alaga.test";

    private const string ParentEmail = "parent@demo.alaga.test";

    private static readonly string[] Children = ["Maya Santos", "Aria Chen", "Olivia Martin", "Leo Okafor"];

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
    public async Task TheMilestone14Checklist_WithTheDemoDataAlone()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            // Thirteen days from now: after every other test's day.
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(13);
            await SetClockAsync(office, day, "09:30");

            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Busy Bees" }).ClickAsync();
            foreach (var name in Children)
            {
                await tablet.GetByRole(AriaRole.Button, new() { Name = $"Check in {name}" }).ClickAsync();
            }
            await Assertions.Expect(Tab(tablet, "Busy Bees").GetByTestId("room-count")).ToHaveTextAsync("4");

            // (1) A photo of 3 children, all with consent: saved without a warning, in each report.
            await TakePhotoAsync(tablet, ["Maya Santos", "Aria Chen", "Olivia Martin"], "Block tower");
            await Assertions.Expect(tablet.GetByTestId("room-message")).Not.ToContainTextAsync("isn't shared");
            foreach (var name in new[] { "Maya Santos", "Aria Chen", "Olivia Martin" })
            {
                await tablet.GetByRole(AriaRole.Button, new() { Name = $"Report for {name}" }).ClickAsync();
                var inReport = tablet.GetByTestId("report-photo").Filter(new() { HasText = "Block tower" });
                await Assertions.Expect(inReport).ToHaveCountAsync(1);
                await Assertions.Expect(inReport.GetByTestId("photo-not-shared")).ToHaveCountAsync(0);
                await tablet.GetByRole(AriaRole.Button, new() { Name = "Close the report" }).ClickAsync();
            }
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Leo Okafor" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-photo")).ToHaveCountAsync(0);
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Close the report" }).ClickAsync();

            // (2) A photo with Leo, whose family declined: the tablet warns, and it isn't shared.
            await TakePhotoAsync(tablet, ["Maya Santos", "Leo Okafor"], "Puppet show",
                warning: "Leo Okafor has no photo consent: this photo won't be shared with any family.");
            await Assertions.Expect(tablet.GetByTestId("room-message")).ToContainTextAsync("It isn't shared with families: Leo Okafor has no photo consent.");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Maya Santos" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-photo").Filter(new() { HasText = "Puppet show" }).GetByTestId("photo-not-shared"))
                .ToHaveTextAsync("Not shared: no photo consent for Leo Okafor");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Close the report" }).ClickAsync();

            // And one without Maya.
            await TakePhotoAsync(tablet, ["Aria Chen", "Olivia Martin"], "Water play");

            // (3) Maya's parent sees the photo with Maya, but not the one with Leo, nor the one without Maya.
            var parent = await SignedInAsync(ParentEmail);
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            var photo = parent.GetByTestId("family-photo").Filter(new() { HasText = "Block tower" });
            await Assertions.Expect(photo).ToHaveCountAsync(1);
            await Assertions.Expect(parent.GetByTestId("family-photo").Filter(new() { HasText = "Puppet show" })).ToHaveCountAsync(0);
            await Assertions.Expect(parent.GetByTestId("family-photo").Filter(new() { HasText = "Water play" })).ToHaveCountAsync(0);
            var image = photo.Locator("img");
            await parent.WaitForFunctionAsync("img => img.complete && img.naturalWidth > 0", await image.ElementHandleAsync());

            await photo.GetByRole(AriaRole.Button, new() { Name = "Like Block tower at" }).ClickAsync();
            await Assertions.Expect(photo.GetByTestId("family-photo-likes")).ToHaveTextAsync("Liked by you");
            await photo.GetByLabel("Comment").FillAsync("Look how tall!");
            await photo.GetByRole(AriaRole.Button, new() { Name = "Send the comment" }).ClickAsync();
            await Assertions.Expect(photo.GetByTestId("family-photo-comment")).ToContainTextAsync("Look how tall!");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Aria Chen" }).ClickAsync();
            var onTablet = tablet.GetByTestId("report-photo").Filter(new() { HasText = "Block tower" });
            await Assertions.Expect(onTablet.GetByTestId("photo-comment")).ToHaveTextAsync("💬 Demo Parent (Maya Santos's family): Look how tall!");

            // (4) The copied link: not for the director, and not for the parent once 15 minutes have passed.
            var link = WebUrl("/" + await photo.Locator("img").GetAttributeAsync("src"));
            Assert.Equal(200, (await parent.Context.APIRequest.GetAsync(link)).Status);
            Assert.Equal(404, (await office.Context.APIRequest.GetAsync(link)).Status);
            await SetClockAsync(office, day, "09:50");
            Assert.Equal(404, (await parent.Context.APIRequest.GetAsync(link)).Status);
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

    /// <summary>Selects exactly <paramref name="children"/>, then takes a photo of them.</summary>
    private static async Task TakePhotoAsync(IPage tablet, string[] children, string caption, string? warning = null)
    {
        foreach (var name in Children)
        {
            await tablet.GetByLabel($"Select {name}").SetCheckedAsync(children.Contains(name));
        }
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Add a photo of selected" }).ClickAsync();
        var form = tablet.GetByTestId("photo-form");
        if (warning is null)
        {
            await Assertions.Expect(form.GetByTestId("photo-no-consent")).ToHaveCountAsync(0);
        }
        else
        {
            await Assertions.Expect(form.GetByTestId("photo-no-consent")).ToContainTextAsync(warning);
        }
        await FileInputs.ChooseAsync(form.GetByLabel("Take or choose the photo"), TurnedPhoto);
        await Assertions.Expect(form.GetByTestId("photo-chosen")).ToHaveTextAsync("phone-photo-turned.jpg");
        await form.GetByLabel("Caption (optional)").FillAsync(caption);
        await form.GetByRole(AriaRole.Button, new() { Name = "Save the photo" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("photo-form")).ToHaveCountAsync(0);
        await Assertions.Expect(tablet.GetByTestId("room-message")).ToContainTextAsync("Photo saved for");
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
        await page.GetByLabel("Tablet name").FillAsync("Photos checklist tablet");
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
