using System.Net.Http.Json;
using System.Security.Claims;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Web.Email;
using Alaga.Web.Enrollment;
using Alaga.Web.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.5, task 4, in a real browser with the demo data: the director offers a place; the
/// family accepts on a phone-sized screen, opens the next email, chooses a password and lands on
/// the enrollment forms; they save for later, are told what's missing, fill it in and sign; the
/// signed PDF downloads; the director sees the forms signed, with the PDF; the audit log has it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class EnrollmentFormScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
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
    public async Task TheFamilyAccepts_MakesAnAccount_FillsInAndSignsTheForms_AndTheDirectorSeesThem()
    {
        var child = $"Iris{Guid.NewGuid().ToString("N")[..6]}";
        var parentEmail = $"{child.ToLowerInvariant()}@family.example";
        await WaitingAsync(child, parentEmail);

        // The director offers a place in Busy Bees.
        var director = await SignedInAsync(DirectorEmail);
        await director.GotoAsync(WebUrl("/app/enrollment"));
        await Assertions.Expect(director.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var entry = director.GetByTestId("inquiry").Filter(new() { HasText = $"{child} Test" });
        await entry.GetByRole(AriaRole.Button, new() { Name = "Offer a place…" }).ClickAsync();
        await entry.GetByTestId("offer-form").GetByLabel("Room").SelectOptionAsync(DemoData.ToddlerRoom.Id.ToString());
        await entry.GetByRole(AriaRole.Button, new() { Name = "Send the offer" }).ClickAsync();
        await Assertions.Expect(entry.GetByTestId("offer-state")).ToContainTextAsync("Waiting for the family");

        // The family accepts on their phone.
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 390, Height = 844 } });
        var family = await context.NewPageAsync();
        await family.GotoAsync(await LinkAsync(parentEmail, "A place for"));
        await family.GetByRole(AriaRole.Button, new() { Name = "Accept the place" }).ClickAsync();
        await Assertions.Expect(family.GetByTestId("offer-answer")).ToContainTextAsync($"Next come {child}'s enrollment forms");

        // The next email: choose a password, and land on the forms.
        await family.GotoAsync(await LinkAsync(parentEmail, "Next:"));
        await family.GetByLabel("Password", new() { Exact = true }).FillAsync(DemoData.Password);
        await family.GetByLabel("Type it again").FillAsync(DemoData.Password);
        await family.GetByRole(AriaRole.Button, new() { Name = "Choose password and sign in" }).ClickAsync();
        await Assertions.Expect(family.GetByRole(AriaRole.Heading, new() { Name = $"Enrollment forms for {child}" })).ToBeVisibleAsync();
        await Assertions.Expect(family.GetByTestId("enrollment-place")).ToContainTextAsync($"{DemoData.CentreName}, {DemoData.ToddlerRoom.Name}");
        await Assertions.Expect(family.GetByLabel("Full name").First).ToHaveValueAsync("Olive Test");

        // Save for later, then try to sign before it's complete.
        await family.GetByLabel("Allergies (leave empty if none)").FillAsync("Peanuts");
        await family.GetByLabel(new System.Text.RegularExpressions.Regex("severe reaction")).CheckAsync();
        await family.GetByRole(AriaRole.Button, new() { Name = "Save for later" }).ClickAsync();
        await Assertions.Expect(family.GetByTestId("enrollment-saved")).ToBeVisibleAsync();
        await Assertions.Expect(family.GetByLabel("Allergies (leave empty if none)")).ToHaveValueAsync("Peanuts");
        await family.GetByRole(AriaRole.Button, new() { Name = "Sign and send" }).ClickAsync();
        var problems = family.GetByTestId("enrollment-problems");
        await Assertions.Expect(problems).ToContainTextAsync("Name at least one emergency contact.");
        await Assertions.Expect(problems).ToContainTextAsync("Type your full name to sign.");

        // Fill in the rest and sign.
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
        var pdfHref = await family.GetByTestId("enrollment-pdf").GetAttributeAsync("href");
        var pdf = await family.APIRequest.GetAsync(WebUrl("/" + pdfHref));
        Assert.Equal(200, pdf.Status);
        Assert.Equal("application/pdf", pdf.Headers["content-type"]);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((await pdf.BodyAsync())[..4]));

        // The family's home lists the forms as signed.
        await family.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(family.GetByTestId("family-enrollment-form")).ToContainTextAsync($"{child} Test, {DemoData.CentreName}: signed");
        await context.DisposeAsync();

        // The director sees the forms signed, and gets the PDF.
        await director.ReloadAsync();
        await Assertions.Expect(director.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var place = director.GetByTestId("accepted-place").Filter(new() { HasText = $"{child} Test" });
        await Assertions.Expect(place.GetByTestId("forms-state")).ToContainTextAsync("Signed by Olive Test");
        var officePdf = await director.APIRequest.GetAsync(WebUrl("/" + await place.GetByTestId("forms-pdf").GetAttributeAsync("href")));
        Assert.Equal(200, officePdf.Status);

        await director.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(director.GetByText($"Enrollment forms signed: {child} Test").First).ToBeVisibleAsync();
    }

    /// <summary>A two-year-old on the demo centre's waitlist, as the inquiry form puts them there.</summary>
    private async Task WaitingAsync(string child, string parentEmail)
    {
        var signedOut = new ClaimsPrincipal(new ClaimsIdentity());
        var form = new InquiryService(new SignedInDatabase(fixture, signedOut), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = signedOut },
            TimeProvider.System, new DevelopmentOutbox(), new InquiryLimiter(), NullLogger<InquiryService>.Instance);
        var start = DateOnly.FromDateTime(DateTime.Today).AddMonths(2);
        var result = await form.SubmitAsync(DemoData.CentreId, new InquiryInput(
            child, "Test", start.AddMonths(-24), start, CareDays.Weekdays, "Olive Test", parentEmail, "416 555 0100", null, Consent: true),
            "192.0.2.30", "https://alaga.example/");
        Assert.True(result.Sent);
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
