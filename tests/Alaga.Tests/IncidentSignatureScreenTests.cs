using System.Globalization;
using System.Net.Http.Json;
using Alaga.Data.Demo;
using Microsoft.Playwright;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.6, task 2, in a real browser with the demo data. An educator logs an incident report
/// for Maya on the tablet; the demo parent, her guardian, is emailed, finds it on Maya's page as
/// waiting for a signature, reads it and signs it by ticking that they read it and typing their
/// name, then downloads the signed PDF; the director sees the signature on Maya's office page, can
/// no longer correct the report, and downloads the same PDF; the audit log says all of it.
/// </summary>
/// <remarks>
/// The demo clock is set four days ahead, the menu test's day: of the days other browser tests use
/// (one to thirteen days ahead; further, or a past day, and the sign-in and tablet cookies would
/// have run out in the browser), it is the one where none checks Maya in or counts Busy Bees.
/// </remarks>
[Collection(AspireAppCollection.Name)]
public class IncidentSignatureScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task AParentReadsAndSignsMayasIncidentReport_AndTheSignedPdfIsKept()
    {
        var office = await SignedInAsync(DirectorEmail);
        try
        {
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime).AddDays(4);
            await SetClockAsync(office, day, "10:00");
            const string WhatHappened = "Pinched her finger in the cubby door while putting her boots away.";

            var tablet = await RegisteredTabletAsync();
            await UnlockAsync(tablet, "Liam Fraser", "1357");
            await Tab(tablet, "Busy Bees").ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Maya Santos" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Log an incident for Maya Santos", Exact = true }).ClickAsync();
            var form = tablet.GetByTestId("incident-form");
            await Assertions.Expect(form.GetByLabel("When it happened")).ToHaveValueAsync("10:00");
            await form.GetByLabel("What happened").FillAsync(WhatHappened);
            await form.GetByLabel("Injury (leave empty if there was none)").FillAsync("Red mark on her right index finger.");
            await form.GetByLabel("First aid given").FillAsync("Cold cloth for five minutes.");
            await form.GetByRole(AriaRole.Button, new() { Name = "Save the incident report" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("room-message"))
                .ToHaveTextAsync("Incident report saved for Maya Santos. A director can see it on Maya Santos's page in the office.");

            // The demo parent is emailed, whatever their email settings.
            var email = Assert.Single(await OutboxAsync(), m => m.To == ParentEmail && m.Body.Contains(WhatHappened, StringComparison.Ordinal));
            Assert.Equal("Incident report for Maya: please read and sign", email.Subject);
            Assert.Contains("Injury: Red mark on her right index finger.", email.Body, StringComparison.Ordinal);

            // On Maya's page, the report waits for a signature.
            var parent = await SignedInAsync(ParentEmail);
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            var listed = parent.GetByTestId("family-incident").Filter(new() { HasText = day.ToString("dddd, MMMM d, '10:00 AM'", CultureInfo.InvariantCulture) });
            await Assertions.Expect(listed.GetByTestId("family-incident-state")).ToHaveTextAsync("Please read and sign");
            await listed.GetByRole(AriaRole.Link).ClickAsync();
            await parent.WaitForURLAsync(url => url.Contains("/incidents/", StringComparison.Ordinal));
            if (email.Link is not null)
            {
                Assert.EndsWith(new Uri(parent.Url).AbsolutePath, email.Link, StringComparison.Ordinal);
            }

            var details = parent.GetByTestId("family-incident-details");
            await Assertions.Expect(details).ToContainTextAsync(WhatHappened);
            await Assertions.Expect(details).ToContainTextAsync("Cold cloth for five minutes.");
            await Assertions.Expect(details).ToContainTextAsync("Liam Fraser");
            var sign = parent.GetByTestId("sign-incident");
            await sign.GetByRole(AriaRole.Button, new() { Name = "Sign the report" }).ClickAsync();
            await Assertions.Expect(parent.GetByTestId("sign-problem")).ToHaveTextAsync("Type your full name to sign.");
            await sign.GetByLabel("Type your full name to sign").FillAsync("Demo Parent");
            await sign.GetByRole(AriaRole.Button, new() { Name = "Sign the report" }).ClickAsync();
            await Assertions.Expect(parent.GetByTestId("sign-problem")).ToHaveTextAsync("Tick the box to say you have read the report.");
            // The name typed stays in the box.
            await Assertions.Expect(sign.GetByLabel("Type your full name to sign")).ToHaveValueAsync("Demo Parent");
            await sign.GetByLabel("I have read this incident report").CheckAsync();
            await sign.GetByRole(AriaRole.Button, new() { Name = "Sign the report" }).ClickAsync();
            await Assertions.Expect(parent.GetByTestId("family-incident-signed-now"))
                .ToHaveTextAsync("Thank you. Your signature is saved, and a copy of the signed report is kept in Maya's file.");
            await Assertions.Expect(parent.GetByTestId("family-incident-signature"))
                .ToHaveTextAsync($"Signed by Demo Parent on {day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)} at 10:00 AM.");
            await Assertions.Expect(parent.GetByTestId("sign-incident")).ToHaveCountAsync(0);

            // The parent downloads the signed PDF.
            var download = await parent.RunAndWaitForDownloadAsync(() => parent.GetByTestId("family-incident-pdf").ClickAsync());
            Assert.Equal($"incident-report-Maya-Santos-{day:yyyy-MM-dd}.pdf", download.SuggestedFilename);
            var pdf = await File.ReadAllBytesAsync((await download.PathAsync())!);
            var text = PdfText(pdf);
            Assert.Contains(WhatHappened, text, StringComparison.Ordinal);
            Assert.Contains($"read this report and signed it electronically in Alaga on {day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)} at 10:00 AM", text, StringComparison.Ordinal);
            Assert.Contains($"signed in as {ParentEmail}.", text, StringComparison.Ordinal);

            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            await Assertions.Expect(listed.GetByTestId("family-incident-state"))
                .ToHaveTextAsync($"Signed by Demo Parent on {day.ToString("MMMM d", CultureInfo.InvariantCulture)}");

            // The director sees the signature on Maya's page, can't correct the report, and gets the same PDF.
            await office.GotoAsync(WebUrl($"/app/children/{DemoData.Maya.Id}"));
            await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
            var incident = office.GetByTestId("incident").Filter(new() { HasText = WhatHappened });
            await Assertions.Expect(incident.GetByTestId("incident-family")).ToContainTextAsync("Signed by Demo Parent on ");
            await Assertions.Expect(incident.GetByRole(AriaRole.Button, new() { Name = "Correct this report" })).ToHaveCountAsync(0);
            var href = await incident.GetByTestId("incident-pdf").GetAttributeAsync("href");
            var answer = await office.Context.APIRequest.GetAsync(WebUrl("/" + href));
            Assert.Equal(200, answer.Status);
            Assert.Equal("application/pdf", answer.Headers["content-type"]);
            Assert.Equal("private, no-store", answer.Headers["cache-control"]);
            Assert.Equal(pdf, await answer.BodyAsync());
            // Someone signed out gets no PDF.
            using (var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = fixture.App.GetEndpoint("web", "https") })
            {
                var anonymous = await http.GetAsync(new Uri("/" + href, UriKind.Relative));
                Assert.NotEqual(System.Net.HttpStatusCode.OK, anonymous.StatusCode);
            }

            await office.GotoAsync(WebUrl("/app/audit"));
            await Assertions.Expect(office.GetByTestId("audit-line").Filter(new() { HasText = "Incident report sent to the family: Maya Santos" }).First)
                .ToContainTextAsync("Emailed to 1 guardian");
            await Assertions.Expect(office.GetByTestId("audit-line").Filter(new() { HasText = "Incident report signed by the family: Maya Santos" }).First)
                .ToContainTextAsync("Signed by: Demo Parent");
            await Assertions.Expect(office.GetByTestId("audit-line").Filter(new() { HasText = "Signed incident report kept as a PDF: Maya Santos" }).First)
                .ToBeVisibleAsync();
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
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, AcceptDownloads = true });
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
        await page.GetByLabel("Tablet name").FillAsync("Signatures tablet");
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
