using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Claims;
using Alaga.Web.Schedule;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 11, in a real browser: a Calgary owner opens last month's claim from the reminder on
/// their first page, looks at what Alaga found, adds the hours and the wage it can't know, marks the claim
/// as sent and sees what changes afterwards. The page also speaks French. An owner in Ontario has none of
/// it, and an educator can't open it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class MonthlyClaimScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Calgary = CentreTime.Zone("America/Edmonton");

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
    public async Task ACalgaryOwner_AddsWhatAlagaCantKnow_AndMarksLastMonthAsSent()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Claimcalgary");
        var today = TimesheetRules.LocalDay(DateTimeOffset.UtcNow, Calgary);
        var month = ClaimCalendar.DefaultMonth(today);
        var (name, sentToday) = (ClaimCalendar.Name(month), $"Sent on {ClaimCalendar.Day(today)}, recorded by Test Claimcalgary-owner.");
        // Maya came for eight hours on every working day, but nobody checked her out on the first.
        var days = await AddLastMonthAsync(organisation, month);
        string Hours(decimal hours) => ClaimCalendar.Hours((int)(hours * 60));
        var attended = 8 * (days.Count - 1);

        // The reminder on the first page opens that month.
        var page = await SignedInAsync(organisation.OwnerEmail);
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var reminder = page.GetByTestId("home-claim-reminder");
        await Assertions.Expect(reminder).ToContainTextAsync("(Claimcalgary Main): " + ClaimCalendar.Due(month, today));
        await reminder.GetByRole(AriaRole.Link, new() { Name = name }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("claim-heading")).ToHaveTextAsync($"Claimcalgary Main: {name}");
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByLabel("Month", new() { Exact = true })).ToHaveValueAsync(month.ToString("yyyy-MM"));
        await Assertions.Expect(page.GetByTestId("claim-standing")).ToContainTextAsync(ClaimCalendar.Due(month, today));

        // What is on it, and what to look at first.
        await Assertions.Expect(page.GetByTestId("claim-program-name")).ToHaveTextAsync("Daycare: children");
        await Assertions.Expect(page.GetByTestId("claim-child-name")).ToHaveTextAsync("Mayumi Ito");
        await Assertions.Expect(page.GetByTestId("claim-child")).ToContainTextAsync("(goes by Maya)");
        await Assertions.Expect(page.GetByTestId("claim-child-usual")).ToContainTextAsync($"{Hours(8 * days.Count)} 100 hours or more");
        await Assertions.Expect(page.GetByTestId("claim-child-hours")).ToHaveTextAsync(Hours(attended));
        await Assertions.Expect(page.GetByTestId("claim-educator-name")).ToHaveTextAsync("Grace Mensah");
        await Assertions.Expect(page.GetByTestId("claim-educator-childcare")).ToHaveTextAsync(Hours(7 * days.Count));
        await Assertions.Expect(page.GetByTestId("claim-educator-wage")).ToHaveTextAsync("Not recorded");
        await Assertions.Expect(page.GetByTestId("claim-not-on")).ToHaveTextAsync("Sophie Lam: No certificate, so no hours can be claimed yet.");
        await Assertions.Expect(page.GetByTestId("claim-check-text")).ToHaveTextAsync(["Never checked out, so not counted", "No wage recorded. The claim asks for it."]);

        // A name in that list opens the days behind the hours, and the missed check-out is added by hand.
        await page.GetByTestId("claim-checks").GetByRole(AriaRole.Button, new() { Name = "Mayumi Ito" }).ClickAsync();
        // Each panel is found by its person's name: just after a click, the one opened before can still be there.
        ILocator Panel(string of) => page.GetByRole(AriaRole.Region, new() { Name = of, Exact = true });
        var (maya, grace) = (Panel("Mayumi Ito"), Panel("Grace Mensah"));
        await Assertions.Expect(maya).ToBeFocusedAsync();
        await Assertions.Expect(maya.GetByTestId("claim-day")).ToHaveCountAsync(days.Count);
        await Assertions.Expect(maya.GetByTestId("claim-day").First).ToContainTextAsync("Never checked out, so not counted.");
        await maya.GetByRole(AriaRole.Button, new() { Name = "Record the hours" }).ClickAsync();
        await Assertions.Expect(maya.GetByTestId("claim-hours-problems").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(["Enter the hours.", "Say why."]);
        await AddHoursAsync(maya, "7.75", "Left at 3:45 PM");
        await Assertions.Expect(maya.GetByTestId("claim-person-status")).ToHaveTextAsync("Added 7.75 h.");
        await Assertions.Expect(maya.GetByTestId("claim-by-hand-entry")).ToContainTextAsync("Hours attended, 7.75 h: Left at 3:45 PM Recorded by Test Claimcalgary-owner on ");
        await Assertions.Expect(page.GetByTestId("claim-child-hours")).ToHaveTextAsync(Hours(attended + 7.75m));

        // The educator's wage, from the first of the month.
        await page.GetByRole(AriaRole.Button, new() { Name = "Days and wage for Grace Mensah" }).ClickAsync();
        await Assertions.Expect(grace.GetByTestId("claim-no-wage")).ToHaveTextAsync("None recorded.");
        await Assertions.Expect(page.GetByTestId("claim-person")).ToHaveCountAsync(1);
        await grace.GetByRole(AriaRole.Button, new() { Name = "Record the wage" }).ClickAsync();
        await Assertions.Expect(grace.GetByTestId("claim-wage-problems")).ToHaveTextAsync("Enter the hourly wage.");
        await grace.GetByLabel("Dollars an hour").FillAsync("21.50");
        await grace.GetByRole(AriaRole.Button, new() { Name = "Record the wage" }).ClickAsync();
        await Assertions.Expect(grace.GetByTestId("claim-person-status")).ToHaveTextAsync($"Recorded $21.50 an hour from {ClaimCalendar.Day(month)}.");
        await Assertions.Expect(page.GetByTestId("claim-educator-wage")).ToHaveTextAsync("$21.50");
        await Assertions.Expect(page.GetByTestId("claim-check-text")).ToHaveTextAsync(["Never checked out, so not counted"]);

        // Sent: the first page stops asking, and this one says what is different afterwards.
        await page.GetByLabel("Confirmation number").FillAsync("C-1042");
        await page.GetByRole(AriaRole.Button, new() { Name = "Mark as sent" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("claim-standing").GetByRole(AriaRole.Status)).ToHaveTextAsync($"{sentToday} Confirmation number: C-1042.");
        await Assertions.Expect(page.GetByTestId("claim-unchanged")).ToHaveTextAsync("Nothing has changed since.");
        await Assertions.Expect(page.GetByTestId("claim-checks").GetByRole(AriaRole.Heading)).ToHaveTextAsync("Still to check");
        await page.GetByRole(AriaRole.Button, new() { Name = "Days for Mayumi Ito" }).ClickAsync();
        await maya.GetByLabel("Add or take off").SelectOptionAsync("off");
        await AddHoursAsync(maya, "0.75", "Left at 3:00 PM");
        await Assertions.Expect(maya.GetByTestId("claim-person-status")).ToHaveTextAsync("Took 0.75 h off.");
        await Assertions.Expect(page.GetByTestId("claim-change")).ToHaveTextAsync(
            $"Mayumi Ito: hours attended were {ClaimCalendar.DecimalHours((int)((attended + 7.75m) * 60))}, now {ClaimCalendar.DecimalHours((attended + 7) * 60)}");
        await Assertions.Expect(page.GetByTestId("claim-changes")).ToContainTextAsync($"ask for an adjustment in the portal by {ClaimCalendar.Day(ClaimCalendar.AdjustBy(today))}.");
        await OpenAsync(page, "/app");
        await Assertions.Expect(page.GetByTestId("home-claim-reminders")).ToHaveCountAsync(0);

        // From Billing it opens at the last month that is over. An entry by hand is taken back after asking once.
        await OpenAsync(page, "/app/billing");
        await page.GetByTestId("billing-claim").ClickAsync();
        await Assertions.Expect(page.GetByTestId("claim-heading")).ToHaveTextAsync($"Claimcalgary Main: {name}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Days for Mayumi Ito" }).ClickAsync();
        await maya.GetByRole(AriaRole.Button, new() { Name = "Remove Hours attended, -0.75 h: Left at 3:00 PM" }).ClickAsync();
        await maya.GetByTestId("confirm-remove").ClickAsync();
        await Assertions.Expect(maya.GetByTestId("claim-person-status")).ToHaveTextAsync("Removed: Hours attended, -0.75 h: Left at 3:00 PM");
        await Assertions.Expect(page.GetByTestId("claim-unchanged")).ToBeVisibleAsync();

        // Marked by mistake: it is to be sent again, unless the centre sends no claims.
        await page.GetByTestId("claim-sent-entry").GetByRole(AriaRole.Button).ClickAsync();
        await page.GetByTestId("claim-sent-entry").GetByTestId("confirm-remove").ClickAsync();
        await Assertions.Expect(page.GetByTestId("claim-standing")).ToContainTextAsync(ClaimCalendar.Due(month, today));
        await page.GetByLabel("Remind this centre's owner and director").UncheckAsync();
        await Assertions.Expect(page.GetByTestId("claim-standing")).ToContainTextAsync("Reminders are off for this centre, as it sends no monthly claims.");
        await OpenAsync(page, "/app");
        await Assertions.Expect(page.GetByTestId("home-claim-reminders")).ToHaveCountAsync(0);

        // This month isn't over, so it can't be marked as sent.
        await OpenAsync(page, "/app/billing/claim");
        await page.GetByLabel("Remind this centre's owner and director").CheckAsync();
        await page.GetByLabel("Month", new() { Exact = true }).SelectOptionAsync(ClaimCalendar.MonthOf(today).ToString("yyyy-MM"));
        await Assertions.Expect(page.GetByTestId("claim-standing")).ToContainTextAsync("isn't over yet, so these hours will still change.");
        await Assertions.Expect(page.GetByTestId("claim-sent")).ToHaveCountAsync(0);

        // The same page in French.
        await page.GetByTestId("language-choice").ClickAsync();
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr");
        await OpenAsync(page, $"/app/billing/claim?month={month:yyyy-MM}");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Demande mensuelle");
        await Assertions.Expect(page.GetByTestId("claim-check-text")).ToHaveTextAsync(["Départ jamais enregistré : non compté"]);
        await Assertions.Expect(page.GetByTestId("claim-educator-childcare")).ToHaveTextAsync($"{7 * days.Count},00 h");
        await Assertions.Expect(page.GetByTestId("claim-educator-wage")).ToHaveTextAsync("21,50 $");
    }

    [Fact]
    public async Task TwoQuickChoices_ShowTheLastMonth_AndASecondClickSavesNothing()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Claimquick");
        var today = TimesheetRules.LocalDay(DateTimeOffset.UtcNow, Calgary);
        var (last, current) = (ClaimCalendar.DefaultMonth(today), ClaimCalendar.MonthOf(today));
        await AddLastMonthAsync(organisation, last);
        var page = await SignedInAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/billing/claim");

        // Two months in one tick, as two quick choices on a slow connection arrive: the last one is shown.
        var months = page.GetByLabel("Month", new() { Exact = true });
        var heading = page.GetByTestId("claim-heading");
        for (var round = 0; round < 6; round++)
        {
            foreach (var (first, second) in new[] { (last, current), (current, last) })
            {
                await months.EvaluateAsync(
                    "(list, months) => { for (const month of months) { list.value = month; list.dispatchEvent(new Event('change', { bubbles: true })); } }",
                    new[] { first.ToString("yyyy-MM"), second.ToString("yyyy-MM") });
                await page.WaitForTimeoutAsync(300);
                await Assertions.Expect(months).ToBeEnabledAsync();
                await Assertions.Expect(months).ToHaveValueAsync(second.ToString("yyyy-MM"));
                await Assertions.Expect(heading).ToHaveTextAsync($"Claimquick Main: {ClaimCalendar.Name(second)}");
            }
        }

        // A second click while the first is being saved saves nothing more. A click from a script doesn't
        // take the focus, which is when a field hands over what was typed, so the field is left first.
        async Task ClickTwiceAsync(string button)
        {
            await page.EvaluateAsync("() => document.activeElement.blur()");
            await page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).EvaluateAsync("button => { button.click(); button.click(); }");
        }
        await page.GetByRole(AriaRole.Button, new() { Name = "Days for Mayumi Ito" }).ClickAsync();
        await page.GetByLabel("Hours", new() { Exact = true }).FillAsync("7.75");
        await page.GetByLabel("Why").FillAsync("Left at 3:45 PM");
        await ClickTwiceAsync("Record the hours");
        await Assertions.Expect(page.GetByTestId("claim-person-status")).ToHaveTextAsync("Added 7.75 h.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Days and wage for Grace Mensah" }).ClickAsync();
        await page.GetByLabel("Dollars an hour").FillAsync("21.50");
        await ClickTwiceAsync("Record the wage");
        await Assertions.Expect(page.GetByTestId("claim-educator-wage")).ToHaveTextAsync("$21.50");
        await ClickTwiceAsync("Mark as sent");
        await Assertions.Expect(page.GetByTestId("claim-unchanged")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Mark the adjustment as sent" })).ToBeEnabledAsync();

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        Assert.Single(await db.ClaimHours.Where(h => h.OrganisationId == organisation.Id).ToListAsync());
        Assert.Single(await db.StaffWages.Where(w => w.OrganisationId == organisation.Id).ToListAsync());
        Assert.Single(await db.MonthlyClaims.Where(s => s.OrganisationId == organisation.Id).ToListAsync());
    }

    [Fact]
    public async Task AnOntarioOwner_HasNoClaim_AndAnEducatorCantOpenOne()
    {
        var ontario = await TestAccounts.CreateOrganisationAsync(fixture, "Claimontario");
        var page = await SignedInAsync(ontario.OwnerEmail);
        await Assertions.Expect(page.GetByTestId("home-claim-reminders")).ToHaveCountAsync(0);
        await OpenAsync(page, "/app/billing");
        await Assertions.Expect(page.GetByTestId("billing-claim")).ToHaveCountAsync(0);
        await OpenAsync(page, "/app/billing/claim");
        await Assertions.Expect(page.GetByTestId("claim-no-centres")).ToHaveTextAsync("There is no Alberta centre whose claim you send.");

        var educator = await SignedInAsync(await TestAccounts.CreateAccountAsync(fixture, "claim-educator", Role.Educator, ontario.Id, ontario.CentreId));
        await educator.GotoAsync(WebUrl("/app/billing/claim"));
        await Assertions.Expect(educator.GetByTestId("claim-no-centres")).ToHaveCountAsync(0);
        Assert.StartsWith(WebUrl("/app/not-allowed"), educator.Url, StringComparison.Ordinal);
    }

    /// <summary>Makes the centre one in Calgary with a child and two staff, and gives their hours on last month's working days.</summary>
    private async Task<IReadOnlyList<DateOnly>> AddLastMonthAsync(TestOrganisation organisation, DateOnly month)
    {
        var holidays = ClaimChildren.Holidays(month, ClaimCalendar.LastDayOf(month));
        var days = Enumerable.Range(0, ClaimCalendar.LastDayOf(month).Day).Select(month.AddDays)
            .Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !holidays.ContainsKey(d)).ToList();
        static DateTimeOffset At(DateOnly day, int hour) => TimesheetRules.UtcOf(day, new TimeOnly(hour, 0), Calgary);
        var (started, now) = (month.AddMonths(-3), DateTimeOffset.UtcNow);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var centre = await db.Centres.SingleAsync(c => c.Id == organisation.CentreId);
        (centre.Province, centre.TimeZoneId, centre.OpensAt, centre.ClosesAt) = (Provinces.Alberta, Calgary.Id, new(7, 0), new(18, 0));
        await db.SaveChangesAsync();
        var foxes = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Foxes", AgeGroup = AgeGroup.DayCare19MonthsTo2Years, LicensedCapacity = 12, CreatedAtUtc = now,
        };
        var maya = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = foxes.Id, FirstName = "Mayumi", LastName = "Ito", PreferredName = "Maya",
            DateOfBirth = month.AddMonths(-28), StartDate = started, CreatedAtUtc = now,
        };
        var week = new ChildSchedule { Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = maya.Id, StartsOn = started, RecordedAtUtc = now, RecordedByName = "Olive Owner" };
        foreach (var weekday in Enumerable.Range(1, 5))
        {
            week.Set((DayOfWeek)weekday, (new TimeOnly(8, 0), new TimeOnly(16, 0)));
        }
        StaffMember Staff(string name, StaffQualification qualification, string? certificate) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = name, Kind = StaffKind.Employee, Qualification = qualification,
            QualificationReference = certificate, StartDate = started, CreatedAtUtc = now,
        };
        var (grace, sophie) = (Staff("Grace Mensah", StaffQualification.EarlyChildhoodEducatorLevel2, "AB-1042"), Staff("Sophie Lam", StaffQualification.None, null));
        db.AddRange(foxes, maya, week, grace, sophie, new StaffCredential
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, StaffMemberId = grace.Id, Kind = StaffCredentialKind.EceCertificate, IssuedOn = started, RecordedAtUtc = now, RecordedByName = "Olive Owner",
        });
        void Attend(AttendanceKind kind, DateTimeOffset at, Child? child = null, StaffMember? staff = null, Room? room = null) => db.Add(new AttendanceEvent
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Kind = kind, ChildId = child?.Id, StaffMemberId = staff?.Id, RoomId = room?.Id,
            OccurredAtUtc = at, ReceivedAtUtc = at,
        });
        foreach (var day in days)
        {
            Attend(AttendanceKind.ChildCheckedIn, At(day, 8), maya, room: foxes);
            if (day != days[0])
            {
                Attend(AttendanceKind.ChildCheckedOut, At(day, 16), maya);
            }
            foreach (var staff in new[] { grace, sophie })
            {
                foreach (var (kind, hour) in new[] { (TimePunchKind.ClockIn, 9), (TimePunchKind.ClockOut, 16) })
                {
                    db.Add(new TimePunch
                    {
                        Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, StaffMemberId = staff.Id, Kind = kind, AtUtc = At(day, hour), RecordedByName = staff.FullName,
                    });
                }
                Attend(AttendanceKind.StaffSignedIn, At(day, 9), staff: staff, room: foxes);
                Attend(AttendanceKind.StaffSignedOut, At(day, 16), staff: staff);
            }
        }
        await db.SaveChangesAsync();
        return days;
    }

    private static async Task AddHoursAsync(ILocator person, string hours, string why)
    {
        await person.GetByLabel("Hours", new() { Exact = true }).FillAsync(hours);
        await person.GetByLabel("Why").FillAsync(why);
        await person.GetByRole(AriaRole.Button, new() { Name = "Record the hours" }).ClickAsync();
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
