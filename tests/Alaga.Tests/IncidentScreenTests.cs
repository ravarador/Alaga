using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.6, task 1, in a real browser with the demo data. An educator logs an incident
/// report for Zara on the tablet in Little Explorers, a room no other browser test uses; the form
/// asks for the first aid an injury had; the report shows on the tablet and on Zara's office page;
/// an educator reads it there but can't correct it; the director corrects it; the audit log keeps
/// the report and the correction, before and after. The demo clock isn't moved.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class IncidentScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string DirectorEmail = "director@demo.alaga.test";

    private const string EducatorEmail = "educator@demo.alaga.test";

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
    public async Task AnIncidentLoggedOnTheTablet_IsOnTheChildsPage_AndADirectorCorrectsIt()
    {
        var tablet = await RegisteredTabletAsync();
        await UnlockAsync(tablet, "Liam Fraser", "1357");
        await Tab(tablet, "Little Explorers").ClickAsync();
        var checkIn = tablet.GetByRole(AriaRole.Button, new() { Name = "Check in Zara Ahmed", Exact = true });
        var incidentButton = tablet.GetByRole(AriaRole.Button, new() { Name = "Log an incident for Zara Ahmed", Exact = true });
        // Only a child checked in today can have an incident logged.
        await Assertions.Expect(checkIn.Or(incidentButton).First).ToBeVisibleAsync();
        if (await checkIn.IsVisibleAsync())
        {
            await Assertions.Expect(incidentButton).ToHaveCountAsync(0);
            await checkIn.ClickAsync();
        }

        await incidentButton.ClickAsync();
        var form = tablet.GetByTestId("incident-form");
        await Assertions.Expect(form.GetByLabel("Where")).ToHaveValueAsync("Little Explorers");
        await Assertions.Expect(form.GetByLabel("When it happened")).ToHaveValueAsync(new Regex("^\\d\\d:\\d\\d$"));
        await form.GetByRole(AriaRole.Button, new() { Name = "Save the incident report" }).ClickAsync();
        await Assertions.Expect(form.GetByTestId("incident-problem")).ToHaveTextAsync("Say what happened.");
        await form.GetByLabel("What happened").FillAsync("Tripped on the edge of the rug and bumped her knee.");
        await form.GetByLabel("Injury (leave empty if there was none)").FillAsync("Small red mark on the left knee.");
        await form.GetByRole(AriaRole.Button, new() { Name = "Save the incident report" }).ClickAsync();
        await Assertions.Expect(form.GetByTestId("incident-problem"))
            .ToHaveTextAsync("Say what first aid was given for the injury, or write that none was needed.");
        await form.GetByLabel("First aid given").FillAsync("Cold pack for ten minutes.");
        await form.GetByLabel("Who at the centre was told (for example, the director)").FillAsync("Demo Director");
        await form.GetByRole(AriaRole.Button, new() { Name = "Save the incident report" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("room-message"))
            .ToHaveTextAsync("Incident report saved for Zara Ahmed. A director can see it on Zara Ahmed's page in the office.");
        await Assertions.Expect(form).ToHaveCountAsync(0);

        // Opened again, the form shows what is already logged today.
        await incidentButton.ClickAsync();
        await Assertions.Expect(form.GetByTestId("incident-today").Last).ToContainTextAsync("Little Explorers: Tripped on the edge of the rug and bumped her knee.");
        await Assertions.Expect(form.GetByTestId("incident-today").Last).ToContainTextAsync("(Liam Fraser)");
        await form.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();

        // An educator reads it on Zara's page, and can't correct it.
        var educator = await SignedInAsync(EducatorEmail);
        await educator.GotoAsync(WebUrl($"/app/children/{DemoData.Zara.Id}"));
        await Assertions.Expect(educator.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var seen = educator.GetByTestId("incident").Filter(new() { HasText = "Tripped on the edge of the rug" });
        await Assertions.Expect(seen).ToHaveCountAsync(1);
        await Assertions.Expect(seen.GetByTestId("incident-details")).ToContainTextAsync("Small red mark on the left knee.");
        await Assertions.Expect(seen.GetByTestId("incident-details")).ToContainTextAsync("Cold pack for ten minutes.");
        await Assertions.Expect(seen.GetByTestId("incident-logged")).ToContainTextAsync("Logged by Liam Fraser on ");
        await Assertions.Expect(seen.GetByRole(AriaRole.Button, new() { Name = "Correct this report" })).ToHaveCountAsync(0);

        // The director corrects where it happened.
        var office = await SignedInAsync(DirectorEmail);
        await office.GotoAsync(WebUrl($"/app/children/{DemoData.Zara.Id}"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var incident = office.GetByTestId("incident").Filter(new() { HasText = "Tripped on the edge of the rug" });
        await incident.GetByRole(AriaRole.Button, new() { Name = "Correct this report" }).ClickAsync();
        // While it is corrected, the report is the form.
        var correcting = office.GetByTestId("office-incidents").Locator("form");
        await Assertions.Expect(correcting.GetByLabel("Where")).ToHaveValueAsync("Little Explorers");
        await Assertions.Expect(correcting.GetByLabel("First aid given")).ToHaveValueAsync("Cold pack for ten minutes.");
        await correcting.GetByLabel("Where").FillAsync("Little Explorers, reading corner");
        await correcting.GetByLabel("What happened").FillAsync("");
        await correcting.GetByRole(AriaRole.Button, new() { Name = "Save the correction" }).ClickAsync();
        await Assertions.Expect(correcting.GetByTestId("incident-problem")).ToHaveTextAsync("Say what happened.");
        await correcting.GetByLabel("What happened").FillAsync("Tripped on the edge of the rug and bumped her knee.");
        await correcting.GetByRole(AriaRole.Button, new() { Name = "Save the correction" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("incident-status")).ToHaveTextAsync("The incident report is corrected. The audit log keeps what it said before.");
        await Assertions.Expect(incident.GetByTestId("incident-location")).ToHaveTextAsync("Little Explorers, reading corner");
        await Assertions.Expect(incident.GetByTestId("incident-logged")).ToContainTextAsync("Corrected by Demo Director on ");

        // The audit log keeps the report and the correction.
        await office.GotoAsync(WebUrl("/app/audit"));
        var logged = office.GetByTestId("audit-line").Filter(new() { HasText = "Incident report logged: Zara Ahmed" }).First;
        await Assertions.Expect(logged).ToContainTextAsync("What happened: Tripped on the edge of the rug and bumped her knee.");
        await Assertions.Expect(logged).ToContainTextAsync("Liam Fraser");
        var corrected = office.GetByTestId("audit-line").Filter(new() { HasText = "Incident report corrected: Zara Ahmed" }).First;
        await Assertions.Expect(corrected).ToContainTextAsync("Where: Little Explorers → Little Explorers, reading corner");
        await Assertions.Expect(corrected).ToContainTextAsync("Demo Director");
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
        await page.GetByLabel("Tablet name").FillAsync("Incidents tablet");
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
