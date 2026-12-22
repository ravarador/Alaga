using System.Globalization;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 9, in a real browser, with the demo clock on each side of March 1, 2027: a
/// Calgary owner starts an incident on Safety and records what the province asks for, first by the
/// rules before that day, then by the Act's new ones, where the approved safety plan is posted and
/// every family told. The page also speaks French, and an Ontario centre has none of it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ReportableIncidentScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    // Two Tuesdays. At 3:00 PM Eastern on each it is 2:00 PM in Calgary.
    private static readonly DateOnly Before = new(2027, 2, 9);

    private static readonly DateOnly After = new(2027, 3, 2);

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
    public async Task ACalgaryOwner_RecordsWhatTheProvinceAsksFor_BeforeAndFromMarch2027()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Incidentcalgary");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var centre = await db.Centres.SingleAsync(c => c.Id == organisation.CentreId);
            (centre.Province, centre.TimeZoneId) = (Provinces.Alberta, "America/Edmonton");
            await db.SaveChangesAsync();
        }
        var page = await SignedInAsync(organisation.OwnerEmail);
        try
        {
            page = await MoveClockAsync(page, organisation.OwnerEmail, Before);

            // Safety has none yet, says when the rules change, and asks for what a report needs.
            await OpenAsync(page, "/app/safety");
            var section = page.GetByTestId("safety-incidents");
            await Assertions.Expect(section.GetByTestId("safety-no-incidents")).ToHaveTextAsync("None recorded.");
            await Assertions.Expect(section.GetByTestId("safety-incidents-new-rules")).ToContainTextAsync("New rules start on Monday, March 1, 2027.");
            var form = section.GetByTestId("safety-incident-form");
            await form.GetByRole(AriaRole.Button, new() { Name = "Start the incident" }).ClickAsync();
            await Assertions.Expect(form.GetByTestId("safety-incident-problems").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(
            [
                "Choose what kind of incident it is.", "Say when it happened: the day and the time.", "Say what happened.", "Say what was done straight away.",
            ]);

            // Whether it disrupted care is asked only where the kind doesn't settle that it is critical.
            var disrupted = form.GetByLabel("It closed or disrupted the program while children were there, or put them at risk");
            await form.GetByLabel("What kind of incident it is").SelectOptionAsync(new SelectOptionValue { Label = "Unexpected closure of the program" });
            await Assertions.Expect(disrupted).ToBeVisibleAsync();
            await form.GetByLabel("What kind of incident it is").SelectOptionAsync(new SelectOptionValue { Label = "Accident or injury that needed emergency care or a night in hospital" });
            await Assertions.Expect(disrupted).ToHaveCountAsync(0);
            await FillAsync(form, "13:15", "Leo fell from the climber and broke his arm.", "Called 911 and his mother.");
            await form.GetByRole(AriaRole.Button, new() { Name = "Start the incident" }).ClickAsync();

            await Assertions.Expect(page.GetByTestId("incident-heading")).ToHaveTextAsync("Accident or injury that needed emergency care or a night in hospital");
            await Assertions.Expect(page.GetByTestId("incident-summary")).ToContainTextAsync("Happened February 9, 2027 at 1:15 PM ABT; you became aware February 9, 2027 at 2:0");
            await Assertions.Expect(page.GetByTestId("incident-standing")).ToContainTextAsync("Not reported yet. Report it now: the province asks for the report right away.");
            await Assertions.Expect(page.GetByTestId("incident-critical")).ToContainTextAsync("The province treats this as a critical incident. Start a safety plan right away.");
            await Assertions.Expect(page.GetByTestId("incident-item-label")).ToHaveTextAsync(
            [
                "Tell the parents of each child involved, right away",
                "Report it right away in the Child Care Licensing Portal, under Notes & Activities. If you can't, phone Childcare Connect at 1-844-644-5165",
                "Send the full written incident report within two working days. If the portal already has it, give that day and time",
                "Start a safety plan right away, and record whether your licensing officer asks for it",
            ]);
            var address = new Uri(page.Url).AbsolutePath;

            // The parents, then the report with its number: the written one has until Thursday.
            await RecordAsync(page, "Mark done: Tell the parents", "Recorded: Parents told.");
            await Button(page, "Mark done: Report it right away").ClickAsync();
            await page.GetByLabel("Report number, or who you spoke to").FillAsync("INC-42");
            await page.GetByRole(AriaRole.Button, new() { Name = "Record it" }).ClickAsync();
            await Assertions.Expect(page.GetByTestId("incident-status")).ToHaveTextAsync("Recorded: Reported to Child Care Licensing.");
            await Assertions.Expect(page.GetByTestId("incident-item-recorded").Nth(1)).ToContainTextAsync("· INC-42. Recorded by ");
            await Assertions.Expect(page.GetByTestId("incident-standing")).ToContainTextAsync("The written report is due by the end of Thursday, February 11, 2027.");
            await Assertions.Expect(page.GetByTestId("incident-item-due")).ToHaveTextAsync("The written report is due by the end of Thursday, February 11, 2027.");

            // No safety plan is needed, and an update and the police come later.
            await Button(page, "They don't need it: ").ClickAsync();
            await Assertions.Expect(page.GetByTestId("incident-status")).ToHaveTextAsync("Recorded: Licensing asked for no safety plan or other measure.");
            await page.GetByRole(AriaRole.Button, new() { Name = "Add an update" }).ClickAsync();
            await page.GetByLabel("What's new").FillAsync("Leo is home");
            await page.GetByRole(AriaRole.Button, new() { Name = "Add the update" }).ClickAsync();
            await Assertions.Expect(page.GetByTestId("incident-update")).ToHaveCountAsync(1);
            await RecordAsync(page, "The police became involved", "Recorded: The police became involved.");
            await Assertions.Expect(page.GetByTestId("incident-update")).ToHaveCountAsync(2);
            await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "If something changes" })).ToHaveCountAsync(0);

            // Safety and Inspection say what is left.
            await OpenAsync(page, "/app/safety");
            var row = page.GetByTestId("safety-incident");
            await Assertions.Expect(row.GetByRole(AriaRole.Link)).ToHaveAttributeAsync("href", address);
            await Assertions.Expect(row.GetByTestId("safety-incident-left")).ToHaveTextAsync("1 checklist item left.");
            await OpenAsync(page, "/app/inspection");
            await Assertions.Expect(page.GetByTestId("inspection-incident")).ToContainTextAsync("1 checklist item left. Reported February 9, 2027 at 2:0");
            await Assertions.Expect(page.GetByTestId("inspection-incident").GetByRole(AriaRole.Link)).ToHaveAttributeAsync("href", address);

            // In March the Act's own list applies: here to an allegation of abuse.
            page = await MoveClockAsync(page, organisation.OwnerEmail, After);
            await OpenAsync(page, "/app/safety");
            section = page.GetByTestId("safety-incidents");
            await Assertions.Expect(section.GetByTestId("safety-incident-standing")).ToContainTextAsync("The written report was due by the end of Thursday, February 11, 2027.");
            await Assertions.Expect(section.GetByTestId("safety-incidents-new-rules")).ToHaveCountAsync(0);
            form = section.GetByTestId("safety-incident-form");
            await form.GetByLabel("What kind of incident it is").SelectOptionAsync(new SelectOptionValue { Label = "Abuse or neglect of a child, or an allegation of it" });
            await FillAsync(form, "13:30", "A parent said a staff member grabbed their child's arm.", "The staff member was moved away from children.");
            await form.GetByRole(AriaRole.Button, new() { Name = "Start the incident" }).ClickAsync();
            await Assertions.Expect(page.GetByTestId("incident-critical")).ToContainTextAsync("This is a critical incident (Early Learning and Child Care Act, s. 1(1.1)).");
            await Assertions.Expect(page.GetByTestId("incident-item")).ToHaveCountAsync(6);
            await RecordAsync(page, "Mark done: If there are reasonable grounds to believe a criminal offence", "Recorded: Reported to the police.");
            await RecordAsync(page, "They asked for one: ", "Recorded: Licensing asked for a safety plan or another measure.");
            await Assertions.Expect(page.GetByTestId("incident-item")).ToHaveCountAsync(10);

            // The plan is posted only once it is approved.
            await Button(page, "Mark done: Put the approved plan or measure in place").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Record it" }).ClickAsync();
            await Assertions.Expect(page.GetByTestId("incident-step-problems")).ToHaveTextAsync("Record the plan's approval first.");
            await page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();
            await RecordAsync(page, "Mark done: Send the plan or measure", "Recorded: Safety plan or measure approved.");
            await RecordAsync(page, "Mark done: Put the approved plan or measure in place", "Recorded: Safety plan or measure posted.");
            await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Write to every family (Announcements)" })).ToHaveCountAsync(2);
            await RecordAsync(page, "Mark done: Tell the parents of every child that the plan or measure is posted", "Recorded: Every child's parents told that the safety plan or measure is posted.");
            await RecordAsync(page, "Mark done: Tell the parents of every child at the centre", "Recorded: Every child's parents told what type of incident it was.");
            await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Write to every family (Announcements)" })).ToHaveCountAsync(0);

            // The same page in French.
            address = new Uri(page.Url).AbsolutePath;
            await page.GetByTestId("language-choice").ClickAsync();
            await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr");
            await OpenAsync(page, address);
            await Assertions.Expect(page.GetByTestId("incident-heading")).ToHaveTextAsync("Maltraitance ou négligence envers un enfant, ou allégation en ce sens");
            await Assertions.Expect(page.GetByTestId("incident-standing")).ToContainTextAsync("Pas encore signalé. Signalez-le maintenant");
            await Assertions.Expect(page.GetByTestId("incident-item-label").Nth(8)).ToHaveTextAsync("Mettre en œuvre le plan ou la mesure approuvés, et les afficher dans un endroit bien visible et en évidence au centre");

            // An owner in Ontario has serious occurrences instead, and can't open Calgary's incident.
            var ontario = await SignedInAsync((await TestAccounts.CreateOrganisationAsync(fixture, "Incidentontario")).OwnerEmail);
            await OpenAsync(ontario, "/app/safety");
            await Assertions.Expect(ontario.GetByTestId("safety-occurrences")).ToBeVisibleAsync();
            await Assertions.Expect(ontario.GetByTestId("safety-incidents")).ToHaveCountAsync(0);
            await OpenAsync(ontario, address);
            await Assertions.Expect(ontario.GetByTestId("incident-not-found")).ToHaveTextAsync("That incident wasn't found.");
            await Assertions.Expect(ontario.GetByText("grabbed their child's arm")).ToHaveCountAsync(0);
        }
        finally
        {
            await page.GotoAsync(WebUrl("/app/demo-clock"));
            var reset = page.GetByRole(AriaRole.Button, new() { Name = "Back to the real time" });
            if (await reset.CountAsync() > 0)
            {
                await reset.ClickAsync();
                await Assertions.Expect(page.GetByTestId("demo-clock-status")).ToHaveTextAsync("The clock shows the real time again.");
            }
        }
    }

    /// <summary>When it happened, today, and what was done; when the owner became aware is already filled in with now.</summary>
    private static async Task FillAsync(ILocator form, string at, string what, string action)
    {
        await form.GetByLabel("Time it happened").FillAsync(at);
        await form.GetByLabel("What happened").FillAsync(what);
        await form.GetByLabel("What was done straight away").FillAsync(action);
    }

    /// <summary>The button whose name starts so: what it records, then the checklist item it is on.</summary>
    private static ILocator Button(IPage page, string startsWith) => page.GetByRole(AriaRole.Button, new() { Name = startsWith }).First;

    /// <summary>Records a step as done now.</summary>
    private static async Task RecordAsync(IPage page, string button, string status)
    {
        await Button(page, button).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Record it" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("incident-status")).ToHaveTextAsync(status);
    }

    /// <summary>Moves the demo clock to 3:00 PM Eastern, then signs in again: weeks on, the earlier sign-in has expired.</summary>
    private async Task<IPage> MoveClockAsync(IPage page, string email, DateOnly day)
    {
        await page.GotoAsync(WebUrl("/app/demo-clock"));
        await page.GetByLabel("Date").FillAsync(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await page.GetByLabel("Time").FillAsync("15:00");
        await page.GetByRole(AriaRole.Button, new() { Name = "Set the clock" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("demo-clock-status").Or(page.GetByRole(AriaRole.Heading, new() { Name = "Sign in" }))).ToBeVisibleAsync();
        var again = await SignedInAsync(email);
        await Assertions.Expect(again.GetByTestId("demo-clock-banner")).ToContainTextAsync(day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture));
        return again;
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

    private async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(WebUrl(path));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
