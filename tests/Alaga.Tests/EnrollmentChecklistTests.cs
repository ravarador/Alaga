using System.Globalization;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.5, task 6: the 2.5 checklist in a real browser, with the demo data alone (no setting
/// up). (1) A family sends an inquiry from the public form, signed out on a phone, after reading the
/// demo centre's waitlist policy. (2) The director ranks the waitlist (the demo's sibling first among
/// the toddlers; a staff member's child ahead of the demo preschooler) and sends an offer; the
/// family accepts on their phone. (3) The family makes their account and e-signs the enrollment
/// forms. (4) On the start date (demo clock) the child is in the room with their guardians and
/// pickup list, and on the family's home page. The PAD agreement (2.3) and billing (2.2) wait for
/// those milestones. The child goes to Kinder Club, a room no other test uses, and the test puts the
/// clock back.
/// </summary>
[Collection(AspireAppCollection.Name)]
public partial class EnrollmentChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private const string DirectorEmail = "director@demo.alaga.test";

    private IPlaywright playwright = null!;
    private IBrowser browser = null!;

    public async Task InitializeAsync()
    {
        Assert.Equal(0, Microsoft.Playwright.Program.Main(["install", "chromium"]));
        playwright = await Playwright.CreateAsync();
        browser = await playwright.Chromium.LaunchAsync(new() { Args = ["--no-proxy-server"] });
    }

    public async Task DisposeAsync()
    {
        await browser.DisposeAsync();
        playwright.Dispose();
    }

    [Fact]
    public async Task TheMilestone25Checklist_WithTheDemoDataAlone()
    {
        var child = $"Rosa{Guid.NewGuid().ToString("N")[..6]}";
        var childName = $"{child} Test";
        var parentEmail = $"{child.ToLowerInvariant()}@family.example";
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var firstDay = today.AddDays(6);

        var director = await SignedInAsync(DirectorEmail);
        try
        {
            // (1) The family opens the inquiry form signed out on a phone, reads the policy and asks.
            await director.GotoAsync(WebUrl("/app/enrollment"));
            await Assertions.Expect(director.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            var link = (await director.GetByTestId("inquiry-link").TextContentAsync())!.Trim();

            var phone = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 390, Height = 844 } });
            var family = await phone.NewPageAsync();
            await family.GotoAsync(link);
            await family.GetByText($"How {DemoData.CentreName} orders its waitlist").ClickAsync();
            await Assertions.Expect(family.GetByTestId("inquiry-policy")).ToBeVisibleAsync();
            await family.GetByLabel("First name").FillAsync(child);
            await family.GetByLabel("Last name").FillAsync("Test");
            await family.GetByLabel("Date of birth (or the expected date)").FillAsync(Iso(firstDay.AddMonths(-46)));
            await family.GetByLabel("Start date").FillAsync(Iso(firstDay));
            await family.GetByLabel("Monday").CheckAsync();
            await family.GetByLabel("Wednesday").CheckAsync();
            await family.GetByLabel("Your name").FillAsync("Hana Test");
            await family.GetByLabel("Email").FillAsync(parentEmail);
            await family.GetByLabel(new Regex("may keep these details")).CheckAsync();
            await family.GetByRole(AriaRole.Button, new() { Name = "Send the inquiry" }).ClickAsync();
            await Assertions.Expect(family.GetByTestId("inquiry-sent")).ToContainTextAsync("on the centre's waitlist");
            await family.GotoAsync(await LinkAsync(parentEmail, "Your inquiry"));
            await Assertions.Expect(family.GetByTestId("waitlist-position")).ToHaveTextAsync(PlaceText());

            // (2) The director ranks the waitlist: the demo sibling leads the toddlers; a staff
            // member's child goes ahead of the demo preschooler, who asked first.
            await director.ReloadAsync();
            await Assertions.Expect(director.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            var theo = director.GetByTestId("inquiry").Filter(new() { HasText = "Theo Haddad" });
            await Assertions.Expect(theo.GetByTestId("waitlist-place")).ToHaveTextAsync("1.");
            await Assertions.Expect(theo.GetByLabel("Priority")).ToHaveValueAsync("Sibling");
            var entry = director.GetByTestId("inquiry").Filter(new() { HasText = childName });
            var elena = director.GetByTestId("inquiry").Filter(new() { HasText = "Elena Petrova" });
            await Assertions.Expect(entry.GetByTestId("waitlist-place")).ToHaveTextAsync("2.");
            await entry.GetByLabel("Priority").SelectOptionAsync(new SelectOptionValue { Label = "Staff member's child" });
            await Assertions.Expect(entry.GetByTestId("waitlist-place")).ToHaveTextAsync("1.");
            await Assertions.Expect(elena.GetByTestId("waitlist-place")).ToHaveTextAsync("2.");

            // ...and offers a place in Kinder Club from the day asked for.
            await entry.GetByRole(AriaRole.Button, new() { Name = "Offer a place…" }).ClickAsync();
            await entry.GetByTestId("offer-form").GetByLabel("Room").SelectOptionAsync(DemoData.KindergartenRoom.Id.ToString());
            await Assertions.Expect(entry.GetByLabel("First day")).ToHaveValueAsync(Iso(firstDay));
            await entry.GetByRole(AriaRole.Button, new() { Name = "Send the offer" }).ClickAsync();
            await Assertions.Expect(entry.GetByTestId("offer-state")).ToContainTextAsync("Waiting for the family");

            // The family accepts on their phone.
            await family.GotoAsync(await LinkAsync(parentEmail, "A place for"));
            await family.GetByRole(AriaRole.Button, new() { Name = "Accept the place" }).ClickAsync();
            await Assertions.Expect(family.GetByTestId("offer-answer")).ToContainTextAsync($"Next come {child}'s enrollment forms");

            // (3) The family makes their account and e-signs the enrollment forms.
            await family.GotoAsync(await LinkAsync(parentEmail, "Next:"));
            await family.GetByLabel("Password", new() { Exact = true }).FillAsync(DemoData.Password);
            await family.GetByLabel("Type it again").FillAsync(DemoData.Password);
            await family.GetByRole(AriaRole.Button, new() { Name = "Choose password and sign in" }).ClickAsync();
            await Assertions.Expect(family.GetByRole(AriaRole.Heading, new() { Name = $"Enrollment forms for {child}" })).ToBeVisibleAsync();
            await family.GetByLabel("Dietary needs (leave empty if none)").FillAsync("Vegetarian");
            // The inquiry had no phone number, so the family adds theirs: signing needs one for each person.
            await family.GetByTestId("enrollment-person").Nth(0).GetByLabel("Phone").FillAsync("416 555 0110");
            var second = family.GetByTestId("enrollment-person").Nth(1);
            await second.GetByLabel("Full name").FillAsync("Kenji Test");
            await second.GetByLabel("Relationship to your child").FillAsync("Uncle");
            await second.GetByLabel("Phone").FillAsync("416 555 0111");
            await second.GetByLabel("Emergency contact").CheckAsync();
            await family.GetByLabel("Yes, photos are allowed").CheckAsync();
            await family.GetByLabel("Yes, skin products are allowed").CheckAsync();
            await family.GetByLabel("I confirm these forms are correct").CheckAsync();
            await family.GetByLabel("Type your full name to sign").FillAsync("Hana Test");
            await family.GetByRole(AriaRole.Button, new() { Name = "Sign and send" }).ClickAsync();
            await Assertions.Expect(family.GetByTestId("enrollment-signed")).ToContainTextAsync("Signed by Hana Test");

            await director.ReloadAsync();
            await Assertions.Expect(director.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            var place = director.GetByTestId("accepted-place").Filter(new() { HasText = childName });
            await Assertions.Expect(place.GetByTestId("forms-state")).ToContainTextAsync("Signed by Hana Test");
            await Assertions.Expect(place.GetByTestId("start-state")).ToContainTextAsync($"{childName} is added to Kinder Club on the first day");

            // (4) On the start date, the child is in the room with their guardians and pickup list.
            await SetClockAsync(director, firstDay, "07:00");
            await director.GotoAsync(WebUrl("/app/enrollment"));
            place = director.GetByTestId("accepted-place").Filter(new() { HasText = childName });
            for (var tries = 0; tries < 20 && await place.GetByTestId("started-child").CountAsync() == 0; tries++)
            {
                // The setup runs in the background as soon as the clock moves.
                await Task.Delay(500);
                await director.ReloadAsync();
                await Assertions.Expect(director.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            }
            await director.GotoAsync(WebUrl("/app/children"));
            var kinder = director.GetByTestId("room-children").Filter(new() { HasText = DemoData.KindergartenRoom.Name });
            await kinder.GetByTestId("child").Filter(new() { HasText = childName }).GetByTestId("child-link").ClickAsync();
            await Assertions.Expect(director.GetByTestId("child-name")).ToHaveTextAsync(childName);
            await Assertions.Expect(director.GetByTestId("child-room")).ToHaveTextAsync(DemoData.KindergartenRoom.Name);
            var contacts = director.GetByTestId("contact");
            await Assertions.Expect(contacts).ToHaveCountAsync(2);
            await Assertions.Expect(contacts.Filter(new() { HasText = "Hana Test" })).ToContainTextAsync("Guardian");
            await Assertions.Expect(contacts.Filter(new() { HasText = "Hana Test" }).GetByTestId("contact-pickup")).ToHaveTextAsync("May pick up");
            await Assertions.Expect(contacts.Filter(new() { HasText = "Kenji Test" }).GetByTestId("contact-pickup")).ToHaveTextAsync("Not on the pickup list");
            await Assertions.Expect(director.GetByTestId("child-alerts")).ToContainTextAsync("Vegetarian");

            await family.GotoAsync(WebUrl("/app/family"));
            await Assertions.Expect(family.GetByTestId("family-child-name")).ToHaveTextAsync(childName);
            await phone.DisposeAsync();
        }
        finally
        {
            await director.GotoAsync(WebUrl("/app/demo-clock"));
            var reset = director.GetByRole(AriaRole.Button, new() { Name = "Back to the real time" });
            if (await reset.CountAsync() > 0)
            {
                await reset.ClickAsync();
                await Assertions.Expect(director.GetByTestId("demo-clock-status")).ToHaveTextAsync("The clock shows the real time again.");
            }
        }
    }

    // Other tests' inquiries share the demo centre; the preschool group has the demo's Elena too.
    [GeneratedRegex(@"^\s*\d+(st|nd|rd|th) of \d+ waiting in the preschool group\.\s*$")]
    private static partial Regex PlaceText();

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private async Task SetClockAsync(IPage page, DateOnly day, string time)
    {
        await page.GotoAsync(WebUrl("/app/demo-clock"));
        await page.GetByLabel("Date").FillAsync(Iso(day));
        await page.GetByLabel("Time").FillAsync(time);
        await page.GetByRole(AriaRole.Button, new() { Name = "Set the clock" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("demo-clock-status")).ToHaveTextAsync("Clock set.");
    }

    /// <summary>The link in the site's newest email to an address whose subject starts so.</summary>
    private async Task<string> LinkAsync(string to, string subjectStart)
    {
        using var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        var emails = await http.GetFromJsonAsync<List<OutboxMessage>>("/dev/outbox.json") ?? [];
        return emails.First(m => m.To == to && m.Subject.StartsWith(subjectStart, StringComparison.Ordinal)).Link!;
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

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
