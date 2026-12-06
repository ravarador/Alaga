using System.Globalization;
using System.Net.Http.Json;
using System.Security.Claims;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Email;
using Alaga.Web.Enrollment;
using Alaga.Web.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.5, task 5, in a real browser: a family accepts a place starting in five days and signs
/// the forms; the Enrollment page says the child is added on the first day; the demo clock moves to
/// that day; the child is in the room, with the family's people, pickup list, allergy, photo consent
/// and skin products answer on their page; the family sees the child on their home page; the audit
/// log says the child started. A new organisation of its own, so the demo centre's rooms are left
/// as they are for the other tests.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class EnrollmentStartScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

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
    public async Task OnTheFirstDay_TheChildIsInTheRoom_WithTheFamilysPeople()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, $"Start{suffix}");
        var roomId = Guid.NewGuid();
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.Rooms.Add(new Room
            {
                Id = roomId, OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees",
                AgeGroup = AgeGroup.Toddler, LicensedCapacity = 10, CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var child = $"Juno{suffix}";
        var parentEmail = $"{child.ToLowerInvariant()}@family.example";
        var firstDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(5);
        await WaitingAsync(organisation.CentreId, child, parentEmail, firstDay);

        var owner = await SignedInAsync(organisation.OwnerEmail);
        try
        {
            // The owner offers the place from the day asked for; the family accepts, makes their account and signs.
            await owner.GotoAsync(WebUrl("/app/enrollment"));
            await Assertions.Expect(owner.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            var entry = owner.GetByTestId("inquiry").Filter(new() { HasText = $"{child} Test" });
            await entry.GetByRole(AriaRole.Button, new() { Name = "Offer a place…" }).ClickAsync();
            await entry.GetByTestId("offer-form").GetByLabel("Room").SelectOptionAsync(roomId.ToString());
            await Assertions.Expect(entry.GetByLabel("First day")).ToHaveValueAsync(firstDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await entry.GetByRole(AriaRole.Button, new() { Name = "Send the offer" }).ClickAsync();
            await Assertions.Expect(entry.GetByTestId("offer-state")).ToContainTextAsync("Waiting for the family");

            var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 390, Height = 844 } });
            var family = await context.NewPageAsync();
            await family.GotoAsync(await LinkAsync(parentEmail, "A place for"));
            await family.GetByRole(AriaRole.Button, new() { Name = "Accept the place" }).ClickAsync();
            await Assertions.Expect(family.GetByTestId("offer-answer")).ToContainTextAsync($"Next come {child}'s enrollment forms");
            await family.GotoAsync(await LinkAsync(parentEmail, "Next:"));
            await family.GetByLabel("Password", new() { Exact = true }).FillAsync(DemoData.Password);
            await family.GetByLabel("Type it again").FillAsync(DemoData.Password);
            await family.GetByRole(AriaRole.Button, new() { Name = "Choose password and sign in" }).ClickAsync();
            await Assertions.Expect(family.GetByRole(AriaRole.Heading, new() { Name = $"Enrollment forms for {child}" })).ToBeVisibleAsync();
            await family.GetByLabel("Allergies (leave empty if none)").FillAsync("Sesame");
            await family.GetByLabel(new System.Text.RegularExpressions.Regex("severe reaction")).CheckAsync();
            var second = family.GetByTestId("enrollment-person").Nth(1);
            await second.GetByLabel("Full name").FillAsync("Grace Test");
            await second.GetByLabel("Relationship to your child").FillAsync("Grandmother");
            await second.GetByLabel("Phone").FillAsync("416 555 0101");
            await second.GetByLabel("Emergency contact").CheckAsync();
            await second.GetByLabel($"May pick up {child}").CheckAsync();
            await family.GetByLabel("Yes, photos are allowed").CheckAsync();
            await family.GetByLabel("No skin products").CheckAsync();
            await family.GetByLabel("I confirm these forms are correct").CheckAsync();
            await family.GetByLabel("Type your full name to sign").FillAsync("Olive Test");
            await family.GetByRole(AriaRole.Button, new() { Name = "Sign and send" }).ClickAsync();
            await Assertions.Expect(family.GetByTestId("enrollment-signed")).ToContainTextAsync("Signed by Olive Test");

            // Before the first day: signed, and waiting for it.
            await owner.ReloadAsync();
            await Assertions.Expect(owner.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            var place = owner.GetByTestId("accepted-place").Filter(new() { HasText = $"{child} Test" });
            await Assertions.Expect(place.GetByTestId("start-state")).ToContainTextAsync($"{child} Test is added to Busy Bees on the first day, with the people on the forms");
            await family.GotoAsync(WebUrl("/app/family"));
            await Assertions.Expect(family.GetByTestId("family-child")).ToHaveCountAsync(0);

            // The demo clock moves to the first day.
            await SetClockAsync(owner, firstDay, "07:00");
            await owner.GotoAsync(WebUrl("/app/enrollment"));
            place = owner.GetByTestId("accepted-place").Filter(new() { HasText = $"{child} Test" });
            for (var tries = 0; tries < 20 && await place.GetByTestId("started-child").CountAsync() == 0; tries++)
            {
                // The setup runs in the background as soon as the clock moves.
                await Task.Delay(500);
                await owner.ReloadAsync();
                await Assertions.Expect(owner.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            }
            await place.GetByTestId("started-child").ClickAsync();

            await Assertions.Expect(owner.GetByTestId("child-name")).ToHaveTextAsync($"{child} Test");
            await Assertions.Expect(owner.GetByTestId("child-room")).ToHaveTextAsync("Busy Bees");
            await Assertions.Expect(owner.GetByTestId("child-alerts")).ToContainTextAsync("Sesame");
            var contacts = owner.GetByTestId("contact");
            await Assertions.Expect(contacts).ToHaveCountAsync(2);
            await Assertions.Expect(contacts.Filter(new() { HasText = "Olive Test" }).GetByTestId("contact-pickup")).ToHaveTextAsync("May pick up");
            await Assertions.Expect(contacts.Filter(new() { HasText = "Grace Test" }).GetByTestId("contact-pickup")).ToHaveTextAsync("May pick up");
            await Assertions.Expect(owner.GetByTestId("photo-consent")).ToContainTextAsync("Given by Olive Test, on the enrollment forms");
            await Assertions.Expect(owner.GetByTestId("child-skin-products")).ToHaveTextAsync("Not allowed: don't apply any");
            var pdf = await owner.APIRequest.GetAsync(WebUrl("/" + await owner.GetByTestId("child-enrollment-pdf").GetAttributeAsync("href")));
            Assert.Equal(200, pdf.Status);

            // The family sees their child from the first day.
            await family.GotoAsync(WebUrl("/app/family"));
            await Assertions.Expect(family.GetByTestId("family-child-name")).ToHaveTextAsync($"{child} Test");
            await context.DisposeAsync();

            await owner.GotoAsync(WebUrl("/app/audit"));
            await Assertions.Expect(owner.GetByText($"Child started at the centre: {child} Test").First).ToBeVisibleAsync();
        }
        finally
        {
            await owner.GotoAsync(WebUrl("/app/demo-clock"));
            var reset = owner.GetByRole(AriaRole.Button, new() { Name = "Back to the real time" });
            if (await reset.CountAsync() > 0)
            {
                await reset.ClickAsync();
                await Assertions.Expect(owner.GetByTestId("demo-clock-status")).ToHaveTextAsync("The clock shows the real time again.");
            }
        }
    }

    /// <summary>A two-year-old on the centre's waitlist, wanting a place from a day, as the inquiry form puts them there.</summary>
    private async Task WaitingAsync(Guid centreId, string child, string parentEmail, DateOnly start)
    {
        var signedOut = new ClaimsPrincipal(new ClaimsIdentity());
        var form = new InquiryService(new SignedInDatabase(fixture, signedOut), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = signedOut },
            TimeProvider.System, new DevelopmentOutbox(), new InquiryLimiter(), NullLogger<InquiryService>.Instance);
        var result = await form.SubmitAsync(centreId, new InquiryInput(
            child, "Test", start.AddMonths(-24), start, CareDays.Weekdays, "Olive Test", parentEmail, "416 555 0100", null, Consent: true),
            "192.0.2.31", "https://alaga.example/");
        Assert.True(result.Sent);
    }

    private async Task SetClockAsync(IPage page, DateOnly day, string time)
    {
        await page.GotoAsync(WebUrl("/app/demo-clock"));
        await page.GetByLabel("Date").FillAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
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
