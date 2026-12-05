using System.Globalization;
using System.Net.Http.Json;
using Alaga.Data.Demo;
using Microsoft.Playwright;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.6, task 6: the 1.6 checklist in a real browser, with the demo data alone. The demo
/// data already has what it needs (the demo parent as Maya's guardian, with an email address; the
/// infant Isla in Tiny Steps; Leo, whose family authorized no medication; the tablet staff's PINs),
/// so no rows were added. The sleep-check interval is the centre's own policy, so the director sets
/// it first, as Ravni would.
/// (1) An incident is logged for Maya on the tablet; the parent reads and signs it on their phone;
/// the signed PDF is in Maya's file on her office page.
/// (2) Isla's nap: her first sleep check is late at the interval set for Tiny Steps; the check is
/// recorded with how she lay; the next is due an interval on, and turns late by itself.
/// (3) A dose for Leo, with no authorization, is blocked.
/// (4) The parent authorizes a medication for Maya on their phone; the dose Liam logs on the
/// tablet shows on the parent's side.
/// </summary>
/// <remarks>
/// The demo clock is set 15 days ahead, at 10:00: days 1 to 13 are other tests', and 16 is the
/// medication dose test's. A sign-in made at the real time runs out that far ahead, so the director
/// signs in again once the clock moves, and again once it is back. The test puts the clock and Tiny
/// Steps' interval back, whatever happens.
/// </remarks>
[Collection(AspireAppCollection.Name)]
public class SafetyRecordsChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string DirectorEmail = "director@demo.alaga.test";
    private const string ParentEmail = "parent@demo.alaga.test";
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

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
    public async Task TheMilestone16Checklist_WithTheDemoDataAlone()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            var run = Guid.NewGuid().ToString()[..6];
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(15);
            var dayText = day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture);
            await SetTinyStepsSleepChecksAsync(office, "15");
            office = await MoveClockAsync(office, day, "10:00");

            var parent = await SignedInAsync(ParentEmail, playwright.Devices["iPhone 13"]);
            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Busy Bees").ClickAsync();
            await CheckInAsync(tablet, "Maya Santos");

            // (1) Log an incident; the parent reviews and signs on their phone; the signed PDF is saved to the child's file.
            var whatHappened = $"Bumped her knee on the slide ({run}).";
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Log an incident for Maya Santos", Exact = true }).ClickAsync();
            var incidentForm = tablet.GetByTestId("incident-form");
            await incidentForm.GetByLabel("What happened").FillAsync(whatHappened);
            await incidentForm.GetByLabel("Injury (leave empty if there was none)").FillAsync("A small bruise below her left knee.");
            await incidentForm.GetByLabel("First aid given").FillAsync("Ice pack for ten minutes.");
            await incidentForm.GetByRole(AriaRole.Button, new() { Name = "Save the incident report" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("room-message"))
                .ToHaveTextAsync("Incident report saved for Maya Santos. A director can see it on Maya Santos's page in the office.");
            var email = Assert.Single(await OutboxAsync(), m => m.To == ParentEmail && m.Body.Contains(whatHappened, StringComparison.Ordinal));
            Assert.Equal("Incident report for Maya: please read and sign", email.Subject);

            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            await parent.GetByTestId("family-incident")
                .Filter(new() { HasText = $"{dayText}, 10:00 AM" })
                .Filter(new() { HasText = "Please read and sign" })
                .First.GetByRole(AriaRole.Link).ClickAsync();
            await parent.WaitForURLAsync(url => url.Contains("/incidents/", StringComparison.Ordinal));
            await Assertions.Expect(parent.GetByTestId("family-incident-details")).ToContainTextAsync(whatHappened);
            var sign = parent.GetByTestId("sign-incident");
            await sign.GetByLabel("I have read this incident report").CheckAsync();
            await sign.GetByLabel("Type your full name to sign").FillAsync("Demo Parent");
            await sign.GetByRole(AriaRole.Button, new() { Name = "Sign the report" }).ClickAsync();
            await Assertions.Expect(parent.GetByTestId("family-incident-signed-now"))
                .ToHaveTextAsync("Thank you. Your signature is saved, and a copy of the signed report is kept in Maya's file.");

            await office.GotoAsync(WebUrl($"/app/children/{DemoData.Maya.Id}"));
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            var incident = office.GetByTestId("incident").Filter(new() { HasText = whatHappened });
            await Assertions.Expect(incident.GetByTestId("incident-family")).ToContainTextAsync("Signed by Demo Parent on ");
            var href = await incident.GetByTestId("incident-pdf").GetAttributeAsync("href");
            var answer = await office.Context.APIRequest.GetAsync(WebUrl("/" + href));
            Assert.Equal(200, answer.Status);
            Assert.Equal("application/pdf", answer.Headers["content-type"]);
            var pdf = PdfText(await answer.BodyAsync());
            Assert.Contains(whatHappened, pdf, StringComparison.Ordinal);
            Assert.Contains("signed it electronically in Alaga", pdf, StringComparison.Ordinal);

            // (3) Try to log a medication with no parent authorization; it's blocked.
            await CheckInAsync(tablet, "Leo Okafor");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Medication for Leo Okafor" }).ClickAsync();
            var leo = tablet.GetByTestId("medication-form");
            await Assertions.Expect(leo.GetByTestId("no-medication")).ToHaveTextAsync(
                "No medication is authorized for Leo Okafor today, so none can be given. A guardian authorizes medication on the family pages.");
            await Assertions.Expect(leo.GetByRole(AriaRole.Button, new() { Name = "Record the dose" })).ToHaveCountAsync(0);
            await leo.GetByRole(AriaRole.Button, new() { Name = "Close" }).ClickAsync();

            // (4) A parent authorizes a medication in the app; each dose an educator logs shows on the parent's side.
            var medication = $"Children's ibuprofen 100 mg/5 mL ({run})";
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            await parent.GetByTestId("family-medications-link").ClickAsync();
            await parent.WaitForURLAsync(url => url.EndsWith("/medications", StringComparison.Ordinal));
            var authorize = parent.GetByTestId("authorize-medication");
            await authorize.GetByLabel("Medication, as on the label").FillAsync(medication);
            await authorize.GetByLabel("How much each time").FillAsync("5 mL");
            await authorize.GetByLabel("Time", new() { Exact = true }).FillAsync("10:00");
            await authorize.GetByLabel("First day").FillAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await authorize.GetByLabel("Last day").FillAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await authorize.GetByLabel("Type your full name to sign").FillAsync("Demo Parent");
            await authorize.GetByLabel("I authorize").CheckAsync();
            await authorize.GetByRole(AriaRole.Button, new() { Name = "Authorize" }).ClickAsync();
            await Assertions.Expect(parent.GetByTestId("medication-authorized-now")).ToContainTextAsync("Thank you.");
            var mine = parent.GetByTestId("family-medication").Filter(new() { HasText = medication });
            await Assertions.Expect(mine.GetByTestId("family-no-doses")).ToHaveTextAsync("Not given yet.");

            // The tablet loads the authorization with the day.
            await tablet.ReloadAsync();
            await Assertions.Expect(tablet.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Medication for Maya Santos" }).ClickAsync();
            var dose = tablet.GetByTestId("medication-form");
            await dose.GetByLabel(medication).CheckAsync();
            await dose.GetByLabel("Given at").FillAsync("10:00");
            await dose.GetByRole(AriaRole.Button, new() { Name = "Record the dose" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync($"Dose saved for Maya Santos: {medication}, 5 mL at 10:00 AM.");

            await parent.ReloadAsync();
            await Assertions.Expect(mine.GetByTestId("family-dose")).ToHaveTextAsync($"{dayText} at 10:00 AM, by Liam Fraser");

            // (2) Start an infant's nap; sleep-check prompts appear at the interval the policy sets, and the position is recorded.
            await Tab(tablet, "Tiny Steps").ClickAsync();
            await CheckInAsync(tablet, "Isla Campbell");
            await tablet.GetByLabel("Select Isla Campbell").CheckAsync();
            await Assertions.Expect(tablet.GetByTestId("selected-count")).ToHaveTextAsync("1 selected");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Add to the report of selected" }).ClickAsync();
            await tablet.GetByLabel("What", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Nap" });
            await tablet.GetByLabel("Fell asleep").FillAsync("09:40");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
            var due = tablet.GetByTestId("sleep-check-due");
            await Assertions.Expect(due).ToHaveTextAsync("Sleep check late: was due at 9:55 AM");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sleep check for Isla Campbell" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Isla Campbell is on their back" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("room-message")).ToHaveTextAsync("Sleep check saved for Isla Campbell: on their back.");
            await Assertions.Expect(due).ToHaveTextAsync("Sleep check due at 10:15 AM");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Report for Isla Campbell" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("report-text")).ToHaveTextAsync(["Asleep since 9:40 AM.", "Sleep check: on their back."]);
            // The next prompt comes by itself, at the interval.
            await SetClockAsync(office, day, "10:20");
            await Assertions.Expect(due).ToHaveTextAsync("Sleep check late: was due at 10:15 AM", new() { Timeout = 30_000 });
        }
        finally
        {
            // A sign-in made on one side of a two-week move of the clock doesn't hold on the other:
            // sign in afresh on each side.
            office = await SignedInAsync(DirectorEmail);
            await office.GotoAsync(WebUrl("/app/demo-clock"));
            var reset = office.GetByRole(AriaRole.Button, new() { Name = "Back to the real time" });
            if (await reset.CountAsync() > 0)
            {
                await reset.ClickAsync();
            }
            office = await SignedInAsync(DirectorEmail);
            await office.GotoAsync(WebUrl("/app/demo-clock"));
            await Assertions.Expect(office.GetByRole(AriaRole.Button, new() { Name = "Back to the real time" })).ToHaveCountAsync(0);
            await Assertions.Expect(office.GetByTestId("demo-clock-banner")).ToHaveCountAsync(0);
            await SetTinyStepsSleepChecksAsync(office, "");
        }
    }

    /// <summary>Checks a child in, and waits until the check-in is saved, as an educator would see.</summary>
    private static async Task CheckInAsync(IPage tablet, string name)
    {
        await tablet.GetByRole(AriaRole.Button, new() { Name = $"Check in {name}" }).ClickAsync();
        await Assertions.Expect(tablet.GetByRole(AriaRole.Button, new() { Name = $"Check out {name}" })).ToBeVisibleAsync();
        await Assertions.Expect(tablet.GetByTestId("saving")).ToHaveCountAsync(0);
    }

    private async Task SetTinyStepsSleepChecksAsync(IPage office, string minutes)
    {
        await office.GotoAsync(WebUrl("/app/rooms"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await office.GetByRole(AriaRole.Button, new() { Name = "Change Tiny Steps" }).ClickAsync();
        // Wait for the form to hold the room, or the render that fills it would overwrite the minutes.
        await Assertions.Expect(office.GetByLabel("Room name")).ToHaveValueAsync("Tiny Steps");
        await office.GetByLabel("Check each sleeping child every").FillAsync(minutes);
        await office.GetByRole(AriaRole.Button, new() { Name = "Save changes" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("room-status")).ToContainTextAsync("Saved Tiny Steps");
    }

    private static string PdfText(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Join(" ", document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
    }

    private async Task<List<OutboxMessage>> OutboxAsync()
    {
        using var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        return await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
    }

    private sealed record OutboxMessage(string To, string Subject, string Body, string? Link);

    /// <summary>
    /// Moves the demo clock two weeks or more ahead. A sign-in made at the real time runs out by the
    /// app's clock (seen in this test, 15 days ahead), so the page may show the sign-in form
    /// instead of "Clock set.": the director signs in again, and the banner shows the new day.
    /// </summary>
    private async Task<IPage> MoveClockAsync(IPage office, DateOnly day, string time)
    {
        await office.GotoAsync(WebUrl("/app/demo-clock"));
        await office.GetByLabel("Date").FillAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await office.GetByLabel("Time").FillAsync(time);
        await office.GetByRole(AriaRole.Button, new() { Name = "Set the clock" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("demo-clock-status").Or(office.GetByRole(AriaRole.Heading, new() { Name = "Sign in" }))).ToBeVisibleAsync();
        var again = await SignedInAsync(DirectorEmail);
        await Assertions.Expect(again.GetByTestId("demo-clock-banner"))
            .ToContainTextAsync(day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture));
        return again;
    }

    private async Task SetClockAsync(IPage office, DateOnly day, string time)
    {
        await office.GotoAsync(WebUrl("/app/demo-clock"));
        await office.GetByLabel("Date").FillAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await office.GetByLabel("Time").FillAsync(time);
        await office.GetByRole(AriaRole.Button, new() { Name = "Set the clock" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("demo-clock-status")).ToHaveTextAsync("Clock set.");
    }

    private async Task<IPage> SignedInAsync(string email, BrowserNewContextOptions? device = null)
    {
        var options = device ?? new BrowserNewContextOptions();
        options.IgnoreHTTPSErrors = true;
        var context = await browser.NewContextAsync(options);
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
        await page.GetByLabel("Tablet name").FillAsync("Safety records tablet");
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
