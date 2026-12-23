using System.Globalization;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Billing;
using Alaga.Web.Planner;
using Alaga.Web.Safety;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using UglyToad.PdfPig;
using Billing = Alaga.Data.Demo.CalgaryDemoBilling;
using Demo = Alaga.Data.Demo.CalgaryDemoData;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, tasks 10 and 17: the Alberta checklist in a real browser, on the demo centre in Calgary as
/// it starts, with nothing set up first. The office finds the things left to follow up, next week's schedule
/// has its one gap, a tablet warns at the seventh child in Foxes, the owner sees who owes and sends next
/// month's invoice, the demo parent reads Poppy's day and that invoice, and the Ontario demo's owner sees
/// none of it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class CalgaryChecklistTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Calgary = TimeZoneInfo.FindSystemTimeZoneById(Demo.TimeZoneId);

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
    public async Task TheOffice_FindsWhatIsLeftToFollowUp()
    {
        var made = await MadeOnAsync();
        var page = await SignedInAsync("director@calgary.alaga.test");

        // Whose certificates run out soon, on the first page.
        await Assertions.Expect(page.GetByTestId("home-credential-alert")).ToHaveTextAsync(
            $"Hannah Weiss (Prairie Sky Calgary): First aid: due {Long(made.AddDays(20))}; Record check: due {Long(made.AddDays(-1070).AddYears(3))}");

        // The five rooms have Alberta's age groups, and the rules are under them with their sections.
        await OpenAsync(page, "/app/rooms");
        await Assertions.Expect(page.GetByTestId("room")).ToHaveCountAsync(5);
        await Assertions.Expect(page.GetByTestId("room").Filter(new() { HasText = "Foxes" })).ToContainTextAsync("19 months to under 3 years");
        await page.GetByText("Alberta's rules for each age group").ClickAsync();
        await Assertions.Expect(page.GetByText("ss. 27(1), 27(2), 30(a)").First).ToBeVisibleAsync();

        // The staff: enough of them have first aid, and Sophie's first certificate is due six months after her first day.
        await OpenAsync(page, "/app/staff");
        await Assertions.Expect(page.GetByTestId("staffing-line")).ToHaveTextAsync(
            "First aid: valid certificates on file for 5 of 7 educators; at least 4 needed (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(b)).");
        await page.GetByRole(AriaRole.Link, new() { Name = "Sophie Lam" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("staff-credentials")).ToContainTextAsync($"Level 1 is due by {Long(made.AddDays(-21).AddMonths(6))}");

        // Safety: whom nobody can be called for, the intruder's written report, and this month's drill.
        await OpenAsync(page, "/app/safety");
        await Assertions.Expect(page.GetByTestId("safety-emergency-gap")).ToHaveTextAsync("Fatima Siddiqui (Owls). Missing: an emergency contact who isn't a parent.");
        var intruder = page.GetByTestId("safety-incidents").GetByRole(AriaRole.Listitem).Filter(new() { HasText = "Intruder at the centre" });
        await Assertions.Expect(intruder).ToContainTextAsync("The written report ");
        await Assertions.Expect(intruder).ToContainTextAsync("2 checklist items left.");
        await Assertions.Expect(page.GetByTestId("safety-drill-status")).ToContainTextAsync("Fire drill: none yet in ");
        await Assertions.Expect(page.GetByTestId("safety-drill-row")).ToHaveCountAsync(Demo.DrillMonths);
        var sheet = await PdfTextAsync(page, await page.GetByRole(AriaRole.Link, new() { Name = "Owls (PDF)" }).GetAttributeAsync("href"));
        Assert.Contains("Fatima Siddiqui", sheet);
        Assert.Contains("Blue inhaler in his cubby", sheet);
        Assert.Contains("1-800-332-1414", sheet);

        // Inspection lists the same, and the days nobody checked Kofi out in the last 30.
        await OpenAsync(page, "/app/inspection");
        await Assertions.Expect(page.GetByTestId("inspection-emergency-gap")).ToContainTextAsync("Fatima Siddiqui (Owls).");
        await Assertions.Expect(page.GetByTestId("inspection-safety")).ToContainTextAsync("Intruder at the centre, ");
        var forgotten = Enumerable.Range(1, 29).Select(ago => Today().AddDays(-ago)).Where(d => d >= new DateOnly(made.Year, made.Month, 1).AddMonths(-1) && d < made)
            .Count(d => Demo.AttendanceOn(d, made).Count(e => e.Child == Demo.Kofi) == 1 && Demo.AttendanceOn(d, made).Any(e => e.Child == Demo.Kofi && e.Kind == AttendanceKind.ChildCheckedIn));
        await Assertions.Expect(page.GetByTestId("inspection-not-checked-out").Filter(new() { HasText = "Kofi Asante, " })).ToHaveCountAsync(forgotten);
        // Last month's records for Foxes have Poppy's days in them.
        var month = new DateOnly(made.Year, made.Month, 1).AddMonths(-1);
        var pack = page.GetByTestId("inspection-pack");
        await pack.GetByLabel("Room").SelectOptionAsync(new SelectOptionValue { Label = "Foxes" });
        await pack.GetByLabel("Month").FillAsync(month.ToString("yyyy-MM", CultureInfo.InvariantCulture));
        var records = await PdfTextAsync(page, await pack.GetByTestId("inspection-pack-download").GetAttributeAsync("href"));
        Assert.Contains($"Foxes: records, {Long(month)}", records);
        Assert.Contains("Poppy Lindgren checked in.", records);
        Assert.Contains("Lunch:", records);

        // Last month's claim asks about a day nobody checked Kofi out, and for the wage nobody recorded.
        await OpenAsync(page, $"/app/billing/claim?month={month.ToString("yyyy-MM", CultureInfo.InvariantCulture)}");
        await Assertions.Expect(page.GetByTestId("claim-check").Filter(new() { HasText = "Never checked out, so not counted" })).ToContainTextAsync("Kofi Asante (");
        await Assertions.Expect(page.GetByTestId("claim-check").Filter(new() { HasText = "No wage recorded." })).ToContainTextAsync("Joy Adeyemi");

        // Families wait by kind of care.
        await OpenAsync(page, "/app/enrollment");
        await Assertions.Expect(page.GetByTestId("waitlist-group")).ToHaveTextAsync(
            ["Daycare: infants 12 to under 19 months (1 waiting)", "Daycare: 3 to under 4 years (1 waiting)", "Out-of-school care (1 waiting)"]);

        // Observations go by Flight's goals.
        await OpenAsync(page, "/app/observations");
        await page.GetByLabel("Room").SelectOptionAsync(new SelectOptionValue { Label = "Prairie Sky Calgary · Foxes" });
        await Assertions.Expect(page.GetByTestId("evidence-heading")).ToContainTextAsync("Foxes, ");
        await Assertions.Expect(page.GetByTestId("evidence-foundation")).ToHaveCountAsync(4);
        await Assertions.Expect(page.GetByTestId("evidence-foundations")).ToContainTextAsync("Flight goal");
        await Assertions.Expect(page.GetByTestId("evidence-foundations")).ToContainTextAsync("Diversity and social responsibility");
    }

    [Fact]
    public async Task NextWeek_HasOneGapInWhoIsOnDuty_AndADayOffLeavesARoomShort()
    {
        var weekAfter = Demo.Monday(await MadeOnAsync()).AddDays(7);
        var page = await SignedInAsync("director@calgary.alaga.test");
        await OpenAsync(page, "/app/schedule");
        await Assertions.Expect(page.GetByTestId("schedule-heading")).ToContainTextAsync($"Week of {PlannerRules.Day(weekAfter)}");

        // Every room is covered all week, but nobody may supervise on Thursday once Priya and Caleb have gone.
        await Assertions.Expect(page.GetByTestId("schedule-check-summary")).ToHaveTextAsync("No hour this week breaks a ratio with the shifts planned and the children's usual weeks.");
        await Assertions.Expect(page.GetByTestId("schedule-duty-gap")).ToHaveTextAsync(
            $"{PlannerRules.Day(weekAfter.AddDays(3))}, 3:00 PM to 6:00 PM. Neither the program supervisor nor anyone designated to take their place is on duty. Alta. Reg. 143/2008, Schedule 1, s. 26(1) to (4).");

        // Nina's family is on vacation, so the check doesn't count her.
        await Assertions.Expect(page.GetByTestId("schedule-children-away")).ToHaveTextAsync(
            "Not expected, as their family said they're away: Nina Volkov (Monday, Tuesday, Wednesday, Thursday, Friday).");

        // Joy asked for Friday off. Once it is approved, the check says what Bears would lack.
        await Assertions.Expect(page.GetByTestId("schedule-request-text")).ToHaveTextAsync($"Joy Adeyemi: {PlannerRules.Day(weekAfter.AddDays(4))}");
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new("^Approve Joy Adeyemi's time off") }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("schedule-gaps")).ToContainTextAsync($"Joy Adeyemi, {PlannerRules.Day(weekAfter.AddDays(4))}");
        await Assertions.Expect(page.GetByTestId("schedule-check-problem").First).ToContainTextAsync($"{PlannerRules.Day(weekAfter.AddDays(4))}, 8 AM, in Bears.");
        Assert.All(await page.GetByTestId("schedule-check-problem").AllInnerTextsAsync(), text => Assert.Contains("in Bears.", text));
    }

    [Fact]
    public async Task ATabletInFoxes_WarnsAtTheSeventhChild_AndHasTheEmergencyRecords()
    {
        // Nine in the morning in Calgary, whenever this runs: well before the room's rest period.
        var director = await SignedInAsync("director@calgary.alaga.test");
        try
        {
            await director.GotoAsync(WebUrl("/app/demo-clock"));
            await director.GetByLabel("Date").FillAsync(Today().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await director.GetByLabel("Time").FillAsync("11:00");
            await director.GetByRole(AriaRole.Button, new() { Name = "Set the clock" }).ClickAsync();
            await Assertions.Expect(director.GetByTestId("demo-clock-status").Or(director.GetByRole(AriaRole.Heading, new() { Name = "Sign in" }))).ToBeVisibleAsync();

            var tablet = await SignedInAsync("director@calgary.alaga.test");
            await tablet.GotoAsync(WebUrl("/app/tablets"));
            await tablet.GetByLabel("Tablet name").FillAsync("Foxes tablet");
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
            await tablet.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));
            await tablet.GetByLabel(Demo.Caleb.FullName).CheckAsync();
            await tablet.GetByLabel("Your PIN").FillAsync(Demo.Caleb.Pin!);
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
            await tablet.WaitForURLAsync(url => url.EndsWith("/tablet/home"));
            await Assertions.Expect(tablet.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();

            await tablet.GetByTestId("room-tab").Filter(new() { HasText = "Foxes" }).ClickAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Sign in to Foxes" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("staff-in-room")).ToContainTextAsync(Demo.Caleb.FullName);
            var children = Demo.Children.Where(c => c.Room == Demo.Foxes).ToList();
            foreach (var child in children.Take(6))
            {
                await tablet.GetByRole(AriaRole.Button, new() { Name = $"Check in {child.FirstName} {child.LastName}" }).ClickAsync();
            }
            await Assertions.Expect(tablet.GetByTestId("ratio-rule")).ToHaveTextAsync("19 months to under 3 years: ratio 1:6, groups of up to 12");
            await Assertions.Expect(tablet.GetByTestId("ratio-full")).ToBeVisibleAsync();
            await tablet.GetByRole(AriaRole.Button, new() { Name = $"Check in {children[6].FirstName} {children[6].LastName}" }).ClickAsync();
            await Assertions.Expect(tablet.GetByTestId("ratio-warning")).ToContainTextAsync(
                "Foxes needs 2 staff for 7 children; 1 signed in. Alta. Reg. 143/2008, Schedule 1, s. 27(1).");

            // The records to take outside are on the tablet: whom to call about Anika, and what to do.
            await tablet.GetByRole(AriaRole.Button, new() { Name = "Emergency records" }).ClickAsync();
            await Assertions.Expect(tablet.GetByText("Anaphylactic. EpiPen in the red bag by the Foxes door; call 911, then her mother.").First).ToBeVisibleAsync();
        }
        finally
        {
            var again = await SignedInAsync("director@calgary.alaga.test");
            await again.GotoAsync(WebUrl("/app/demo-clock"));
            var reset = again.GetByRole(AriaRole.Button, new() { Name = "Back to the real time" });
            if (await reset.CountAsync() > 0)
            {
                await reset.ClickAsync();
                await Assertions.Expect(again.GetByTestId("demo-clock-status")).ToHaveTextAsync("The clock shows the real time again.");
            }
        }
    }

    [Fact]
    public async Task TheOwner_SeesWhoOwes_AndSendsNextMonthsInvoice_WhichTheParentReads()
    {
        var made = await MadeOnAsync();
        var month = new DateOnly(made.Year, made.Month, 1);
        var next = month.AddMonths(1);
        static string Text(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        string TotalOf(DateOnly month) => Money.Format(Demo.Children.Sum(c => Billing.BillOf(c, month, made).Sum(l => l.Amount)));
        var page = await SignedInAsync("owner@calgary.alaga.test");

        // Daycare's fees are at the province's limits, and the centre's own are beside them.
        await OpenAsync(page, "/app/billing/fees");
        await Assertions.Expect(page.GetByTestId("fees-daycare").GetByTestId("fee-price")).ToHaveTextAsync(["$326.25", "$230.00", "$150.00"]);
        await Assertions.Expect(page.GetByTestId("fees-services").GetByTestId("fee-title")).ToHaveTextAsync(["Field trip", "Hot lunch"]);

        // This month's invoices went out, but for a child whose fee nobody has chosen.
        await OpenAsync(page, $"/app/billing/invoices?month={Text(month)}");
        await Assertions.Expect(page.GetByTestId("unbilled").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(
            ["Dylan Price: The price list has several fees for: Out-of-school care. Choose theirs."]);
        await Assertions.Expect(page.GetByTestId("nothing-to-send")).ToHaveTextAsync("Every invoice for this month was sent.");
        await Assertions.Expect(page.GetByTestId("sent-summary")).ToContainTextAsync($"24 invoices, {TotalOf(month)} in all. Still owed: $516.25.");
        await Assertions.Expect(page.GetByTestId("changed")).ToHaveCountAsync(0);

        // Two families owe, as the page of the owner's centres says, and one has a credit.
        await OpenAsync(page, "/app/overview");
        await Assertions.Expect(page.GetByTestId("overview-balance")).ToHaveTextAsync(new Regex(@"^\s*\$516\.25 (owed|overdue)\s*$"));
        await page.GetByTestId("overview-balance").GetByRole(AriaRole.Link).ClickAsync();
        await Assertions.Expect(page.GetByTestId("payments-heading")).ToHaveTextAsync("Prairie Sky Calgary");
        await Assertions.Expect(page.GetByTestId("owed-summary")).ToContainTextAsync("2 people owe $516.25 in all");
        await Assertions.Expect(page.GetByTestId("owing").Nth(0)).ToContainTextAsync("Elisa Conti");
        await Assertions.Expect(page.GetByTestId("owing").Nth(0)).ToContainTextAsync("$345.00");
        await Assertions.Expect(page.GetByTestId("owing").Nth(1)).ToContainTextAsync("Kate Fletcher");
        await Assertions.Expect(page.GetByTestId("owing").Nth(1)).ToContainTextAsync("$171.25");
        await Assertions.Expect(page.GetByTestId("owe-nothing").GetByRole(AriaRole.Listitem, new() { IncludeHidden = true }).First).ToHaveTextAsync("Hodan Osman (Zainab Osman), credit of $10.00");

        // Next month's are still to send, two with a trip on them. The demo parent's goes by email.
        await OpenAsync(page, $"/app/billing/invoices?month={Text(next)}");
        await Assertions.Expect(page.GetByTestId("to-send-summary")).ToHaveTextAsync($"24 invoices, {TotalOf(next)} in all. 23 go to people with no email on file, so you print them.");
        await Assertions.Expect(page.GetByTestId("draft").Filter(new() { HasText = "Kate Fletcher" }).GetByTestId("invoice-line")).ToHaveTextAsync(
            ["Full time: 100 hours a month or more $326.25", "Hot lunch $45.00", $"Field trip: Puppet theatre, {Long(Billing.Trips(made).Single(t => t.Child == Demo.Rowan).On)} $18.50"], new() { UseInnerText = true });
        await page.GetByRole(AriaRole.Button, new() { Name = "Send Calgary Parent's invoice" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("send-question")).ToHaveTextAsync($"Email Calgary Parent an invoice of $371.25, to pay by {Long(next)}?");
        await page.GetByTestId("confirm-send").ClickAsync();
        await Assertions.Expect(page.GetByTestId("invoices-status")).ToHaveTextAsync("Sent 1 invoice, by email.");

        var parent = await SignedInAsync("parent@calgary.alaga.test");
        await parent.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(parent.GetByTestId("family-invoices")).ToHaveTextAsync($"Invoices: You owe $371.25, to pay by {Long(next)}.");
        await parent.GetByTestId("family-invoices").GetByRole(AriaRole.Link).ClickAsync();
        await Assertions.Expect(parent.GetByTestId("family-how-to-pay")).ToContainTextAsync("pay@prairiesky.example");
        await Assertions.Expect(parent.GetByTestId("family-invoice")).ToHaveCountAsync(3);
        await Assertions.Expect(parent.GetByTestId("family-invoice").First).ToContainTextAsync($"Pay by {Long(next)}");
        await Assertions.Expect(parent.GetByTestId("family-invoice").Filter(new() { HasText = "Paid" })).ToHaveCountAsync(2);
        await Assertions.Expect(parent.GetByTestId("family-payment")).ToHaveCountAsync(2);
        await parent.GetByTestId("family-invoice").First.GetByRole(AriaRole.Link).ClickAsync();
        var pdf = await PdfTextAsync(parent, "/" + await parent.GetByTestId("family-invoice-pdf").GetAttributeAsync("href"));
        Assert.Contains("Poppy Lindgren", pdf);
        Assert.Contains("Hot lunch $45.00", pdf);
        Assert.Contains("To pay $371.25", pdf);
        Assert.Contains("403-555-0190", pdf);
    }

    [Fact]
    public async Task TheDemoParent_ReadsPoppysDay_AndTheOntarioDemoSeesNoneOfIt()
    {
        var made = await MadeOnAsync();
        var parent = await SignedInAsync("parent@calgary.alaga.test");
        await parent.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(parent.GetByTestId("family-child")).ToHaveCountAsync(1);
        await parent.GotoAsync(WebUrl($"/app/family/{Demo.Poppy.Id}"));
        await Assertions.Expect(parent.GetByTestId("child-room")).ToContainTextAsync("Foxes");

        // The last day Poppy came: her lunch, her nap and how she was.
        var last = Enumerable.Range(1, 14).Select(ago => made.AddDays(-ago)).First(d => Demo.ReportOn(d, made).Any());
        await parent.GetByTestId("report-days").GetByRole(AriaRole.Link, new() { Name = PlannerRules.Day(last) }).First.ClickAsync();
        await Assertions.Expect(parent.GetByTestId("family-report-entry")).ToHaveCountAsync(3);
        await Assertions.Expect(parent.GetByTestId("family-report")).ToContainTextAsync(Demo.ReportOn(last, made).First().Lunch!);
        await parent.GotoAsync(WebUrl($"/app/family/{Demo.Poppy.Id}/portfolio"));
        await Assertions.Expect(parent.GetByTestId("family-observation")).ToHaveCountAsync(2);

        // A friend picks Poppy up next week, as her parent told the centre: they can take that back.
        var pickup = $"Annika Berg (Family friend) picks up on {PlannerRules.Day(Demo.Monday(made).AddDays(9))}, at about 3:30 PM";
        await parent.GotoAsync(WebUrl($"/app/family/{Demo.Poppy.Id}/tell"));
        await Assertions.Expect(parent.GetByTestId("family-told")).ToContainTextAsync(pickup);
        await Assertions.Expect(parent.GetByRole(AriaRole.Button, new() { Name = $"{pickup}: take it back" })).ToBeVisibleAsync();

        var ontario = await SignedInAsync("owner@demo.alaga.test");
        await Assertions.Expect(ontario.GetByTestId("centres")).Not.ToContainTextAsync("Prairie Sky");
        await OpenAsync(ontario, "/app/children");
        await Assertions.Expect(ontario.GetByText("Poppy Lindgren")).ToHaveCountAsync(0);
        await ontario.GotoAsync(WebUrl($"/app/children/{Demo.Poppy.Id}"));
        await Assertions.Expect(ontario.GetByText("Poppy")).ToHaveCountAsync(0);
    }

    private static DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Calgary).DateTime);

    /// <summary>The day the demo data was made, at the centre: what its days count from.</summary>
    private async Task<DateOnly> MadeOnAsync()
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        return CentreTime.DayAt(await db.Centres.Where(c => c.Id == Demo.CentreId).Select(c => c.CreatedAtUtc).SingleAsync(), Demo.TimeZoneId);
    }

    private static string Long(DateOnly day) => day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    private static async Task<string> PdfTextAsync(IPage page, string? href)
    {
        var response = await page.APIRequest.GetAsync(new Uri(new Uri(page.Url), href).ToString());
        Assert.True(response.Ok, $"{href}: {response.Status}");
        using var document = PdfDocument.Open(await response.BodyAsync());
        return string.Join(" ", document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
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
