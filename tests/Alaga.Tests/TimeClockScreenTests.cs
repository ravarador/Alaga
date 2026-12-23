using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.4, task 4, in a real browser with the demo data: Amara unlocks a classroom tablet
/// with her PIN, clocks in, takes a break and clocks out; the director's schedule shows her on
/// the clock, then on a break, then nobody. The test uses the real time, and leaves Amara clocked
/// out, as the demo data has her.
/// </summary>
[Collection(AspireAppCollection.Name)]
public partial class TimeClockScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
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
    public async Task Amara_ClocksIn_TakesABreak_AndClocksOut_AndTheDirectorSeesIt()
    {
        var office = await SignedInAsync(DirectorEmail);
        await office.GotoAsync(WebUrl("/app/schedule"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var onTheClock = office.GetByTestId("schedule-on-the-clock");
        await Assertions.Expect(onTheClock.GetByTestId("schedule-nobody-in")).ToHaveTextAsync("Nobody is clocked in.");

        var tablet = await RegisteredTabletAsync();
        await UnlockAsync(tablet, "Amara Osei", "2468");
        var clock = tablet.GetByTestId("time-clock");
        await Assertions.Expect(clock.GetByTestId("time-clock-state")).ToHaveTextAsync("Clocked out");
        // Clocked out, only "Clock in" is offered.
        await Assertions.Expect(clock.GetByRole(AriaRole.Button)).ToHaveTextAsync(["Clock in"]);

        await clock.GetByRole(AriaRole.Button, new() { Name = "Clock in" }).ClickAsync();
        await Assertions.Expect(clock.GetByTestId("time-clock-message")).ToHaveTextAsync(Punched("Clocked in"));
        await Assertions.Expect(clock.GetByTestId("time-clock-state")).ToHaveTextAsync(Since("Clocked in"));
        await Assertions.Expect(clock.GetByRole(AriaRole.Button)).ToHaveTextAsync(["Start a break", "Clock out"]);

        await onTheClock.GetByRole(AriaRole.Button, new() { Name = "Refresh" }).ClickAsync();
        await Assertions.Expect(onTheClock.GetByTestId("schedule-clocked-in")).ToHaveTextAsync([Since("Amara Osei: in")]);

        await clock.GetByRole(AriaRole.Button, new() { Name = "Start a break" }).ClickAsync();
        await Assertions.Expect(clock.GetByTestId("time-clock-state")).ToHaveTextAsync(Since("On a break"));
        // On a break, the only way on is to end it.
        await Assertions.Expect(clock.GetByRole(AriaRole.Button)).ToHaveTextAsync(["End the break"]);
        await onTheClock.GetByRole(AriaRole.Button, new() { Name = "Refresh" }).ClickAsync();
        await Assertions.Expect(onTheClock.GetByTestId("schedule-clocked-in")).ToHaveTextAsync([Since("Amara Osei: on a break")]);

        await clock.GetByRole(AriaRole.Button, new() { Name = "End the break" }).ClickAsync();
        await Assertions.Expect(clock.GetByTestId("time-clock-message")).ToHaveTextAsync(Punched("Break ended"));
        await clock.GetByRole(AriaRole.Button, new() { Name = "Clock out" }).ClickAsync();
        await Assertions.Expect(clock.GetByTestId("time-clock-message")).ToHaveTextAsync(Punched("Clocked out"));
        await Assertions.Expect(clock.GetByTestId("time-clock-state")).ToHaveTextAsync("Clocked out");

        // The day's punches, in order.
        await clock.GetByTestId("time-clock-today").Locator("summary").ClickAsync();
        await Assertions.Expect(clock.GetByTestId("time-clock-punch"))
            .ToHaveTextAsync([Punched("Clocked in", ""), Punched("Break started", ""), Punched("Break ended", ""), Punched("Clocked out", "")]);

        await onTheClock.GetByRole(AriaRole.Button, new() { Name = "Refresh" }).ClickAsync();
        await Assertions.Expect(onTheClock.GetByTestId("schedule-nobody-in")).ToHaveTextAsync("Nobody is clocked in.");

        // The bar over the room is at its fullest now. "Lock" keeps its corner, however wide the tablet is.
        var lockButton = tablet.GetByRole(AriaRole.Button, new() { Name = "Lock", Exact = true });
        foreach (var width in new[] { 390, 800, 1024, 1280 })
        {
            await tablet.SetViewportSizeAsync(width, 800);
            var name = await tablet.GetByTestId("tablet-unlocked-as").BoundingBoxAsync();
            var box = await lockButton.BoundingBoxAsync();
            Assert.NotNull(name);
            Assert.NotNull(box);
            Assert.True(Math.Abs(box.Y - name.Y) < 1 && Math.Abs(box.X + box.Width - (width - 18)) < 1,
                $"At {width} the name starts at {name.Y}, and Lock at {box.Y}, ending at {box.X + box.Width}.");
        }

        // Another staff member unlocking the tablet sees their own clock, not Amara's.
        await lockButton.ClickAsync();
        await tablet.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/tablet");
        await UnlockAsync(tablet, "Jordan Lee", "3690");
        await Assertions.Expect(tablet.GetByTestId("time-clock").GetByTestId("time-clock-state")).ToHaveTextAsync("Clocked out");
        await Assertions.Expect(tablet.GetByTestId("time-clock").GetByTestId("time-clock-today")).ToHaveCountAsync(0);
    }

    /// <summary>"Clocked in at 7:02 AM." (or without the full stop, in the day's list).</summary>
    private static Regex Punched(string what, string end = ".") =>
        new($"^{Regex.Escape(what)} at {TimePattern}{Regex.Escape(end)}$");

    private static Regex Since(string what) => new($"^{Regex.Escape(what)} since {TimePattern}$");

    private const string TimePattern = @"\d{1,2}:\d{2} (AM|PM)";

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
        await page.GetByLabel("Tablet name").FillAsync("Time clock tablet");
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

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
