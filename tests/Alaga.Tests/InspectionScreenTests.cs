using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Schedule;
using Alaga.Web.Staff;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.6, task 1, in a real browser, in an organisation of its own: the director opens
/// Inspection from the menu and sees an unsigned incident report, a staff member's missing
/// checks, a toddler room with no sleep check interval and an infant's nap unchecked past the
/// room's interval, each linking to the record; and (task 2) the child never checked out, her
/// missing immunization record and the unpublished handbook. A period ending tomorrow is refused,
/// and one before the records were made finds no incident, gap or missed check-out. An educator
/// has no Inspection in the menu. (Task 3) The room's records for the month download as one PDF.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class InspectionScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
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
    public async Task TheDirector_SeesWhatAnInspectorWouldFindMissing()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Inspection");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "inspection-director", Role.Director, organisation.Id, organisation.CentreId);
        var educatorEmail = await TestAccounts.CreateAccountAsync(fixture, "inspection-educator", Role.Educator, organisation.Id, organisation.CentreId);

        // Two days ago at the centre (Toronto): Isla in Tiny Steps (every 15 minutes) slept 1:00 to
        // 2:00 PM with one check at 1:10; she had a fall in the morning that no guardian has signed.
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
        var day = TimesheetRules.LocalDay(DateTimeOffset.UtcNow, zone).AddDays(-2);
        DateTimeOffset At(int hour, int minute) => TimesheetRules.UtcOf(day, new TimeOnly(hour, minute), zone);
        var now = DateTimeOffset.UtcNow;
        var tinySteps = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Tiny Steps",
            AgeGroup = AgeGroup.Infant, LicensedCapacity = 10, SleepCheckMinutes = 15, CreatedAtUtc = now,
        };
        var busyBees = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 10, CreatedAtUtc = now,
        };
        var isla = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = tinySteps.Id,
            FirstName = "Isla", LastName = "Campbell", DateOfBirth = day.AddMonths(-8), CreatedAtUtc = now,
        };
        var grace = new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = "Grace Lee",
            Kind = StaffKind.Employee, Qualification = StaffQualification.None, StartDate = day.AddYears(-1), CreatedAtUtc = now,
        };
        // Trained on every policy, which Ontario asks from January 1, 2027, so that the count below is the same before and after.
        var orientation = new StaffTraining
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, HeldOn = day,
            Policies = string.Join(' ', TrainingRules.ListedIn(Provinces.Ontario).Select(p => p.Key)), RecordedAtUtc = now, RecordedByName = "Inspection Director",
        };
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.AddRange(tinySteps, busyBees, isla, grace, orientation);
            db.Add(new StaffTrainingPerson
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, TrainingId = orientation.Id, StaffMemberId = grace.Id,
            });
            db.AddRange(
                new Incident
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, ChildId = isla.Id,
                    OccurredAtUtc = At(10, 30), Location = "Playground", WhatHappened = "Tripped on the step.", RecordedAtUtc = At(10, 35),
                    RecordedByName = "Grace Lee", FamilyEmailedAtUtc = At(10, 35), FamilyEmailCount = 0,
                },
                new AttendanceEvent
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Kind = AttendanceKind.ChildCheckedIn,
                    ChildId = isla.Id, RoomId = tinySteps.Id, OccurredAtUtc = At(8, 0), ReceivedAtUtc = At(8, 0),
                },
                new ReportEntry
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, ChildId = isla.Id,
                    Kind = ReportEntryKind.Nap, StartedAtUtc = At(13, 0), EndedAtUtc = At(14, 0), OccurredAtUtc = At(14, 0), ReceivedAtUtc = At(14, 0),
                },
                new ReportEntry
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, ChildId = isla.Id,
                    Kind = ReportEntryKind.SleepCheck, Position = SleepPosition.Back, OccurredAtUtc = At(13, 10), ReceivedAtUtc = At(13, 10),
                });
            await db.SaveChangesAsync();
        }

        var page = await SignedInAsync(directorEmail);
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Inspection" }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/inspection"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();

        await Assertions.Expect(page.GetByTestId("inspection-summary")).ToContainTextAsync("9 things to look at.");
        var incident = page.GetByTestId("inspection-incident");
        await Assertions.Expect(incident).ToHaveCountAsync(1);
        await Assertions.Expect(incident).ToContainTextAsync("Isla Campbell");
        await Assertions.Expect(incident).ToContainTextAsync("Playground.");
        await Assertions.Expect(incident).ToContainTextAsync("No guardian has an email address, so the family wasn't emailed; not signed.");
        await Assertions.Expect(incident.GetByRole(AriaRole.Link, new() { Name = "Isla Campbell" })).ToHaveAttributeAsync("href", $"/app/children/{isla.Id}");

        var credential = page.GetByTestId("inspection-credential");
        await Assertions.Expect(credential).ToHaveCountAsync(1);
        await Assertions.Expect(credential).ToContainTextAsync("Grace Lee:");
        await Assertions.Expect(credential).ToContainTextAsync("First aid: missing");

        await Assertions.Expect(page.GetByTestId("inspection-room-without-interval")).ToHaveTextAsync(
            "Busy Bees: no sleep check interval is set, so its sleeping children's checks can't be judged.");
        var gap = page.GetByTestId("inspection-sleep-gap");
        await Assertions.Expect(gap).ToHaveCountAsync(1);
        await Assertions.Expect(gap).ToHaveTextAsync(
            $"Isla Campbell, {InspectionDay(day)}: no check for 50 minutes, from 1:10 PM to 2:00 PM. Tiny Steps checks every 15 minutes.");

        // Task 2: Isla was never checked out, has no immunization record, and no handbook or program statement is published.
        await Assertions.Expect(page.GetByTestId("inspection-not-checked-out")).ToHaveTextAsync(
            $"Isla Campbell, {InspectionDay(day)}: never checked out (last checked in or moved in Tiny Steps at 8:00 AM).");
        await Assertions.Expect(page.GetByTestId("inspection-immunization")).ToContainTextAsync("Isla Campbell (Tiny Steps): No immunization record or exemption on file.");
        await Assertions.Expect(page.GetByTestId("inspection-document-missing")).ToHaveCountAsync(2);
        await Assertions.Expect(page.GetByTestId("inspection-document-missing").First).ToContainTextAsync("No parent handbook is published in Alaga");
        await Assertions.Expect(page.GetByTestId("inspection-safety-none")).ToBeVisibleAsync();

        // Task 3: Tiny Steps' records for the month of the nap, as one PDF.
        var pack = page.GetByTestId("inspection-pack");
        await pack.GetByLabel("Room").SelectOptionAsync(new SelectOptionValue { Label = "Tiny Steps" });
        await pack.GetByLabel("Month").FillAsync(day.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture));
        var (packFrom, packTo) = Alaga.Web.Inspection.RoomPackRules.Month(day, day.AddDays(2));
        var download = await page.RunAndWaitForDownloadAsync(() => pack.GetByTestId("inspection-pack-download").ClickAsync());
        Assert.Equal($"tiny-steps-records-{Iso(packFrom)}-to-{Iso(packTo)}.pdf", download.SuggestedFilename);
        var pdfPath = await download.PathAsync();
        using (var document = UglyToad.PdfPig.PdfDocument.Open(await File.ReadAllBytesAsync(pdfPath!)))
        {
            var text = string.Join(" ", document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
            Assert.Contains("Tiny Steps: records", text);
            Assert.Contains("8:00 AM: Isla Campbell checked in.", text);
            Assert.Contains("Sleep check: on their back.", text);
            Assert.Contains("Playground. Tripped on the step.", text);
        }

        // A period ending tomorrow is refused; one before the records finds no incident or gap.
        var controls = page.GetByTestId("inspection-controls");
        var today = day.AddDays(2);
        await controls.GetByLabel("To").FillAsync(Iso(today.AddDays(1)));
        await controls.GetByRole(AriaRole.Button, new() { Name = "Show" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("inspection-problem")).ToHaveTextAsync("The last day can't be after today.");
        await controls.GetByLabel("From").FillAsync(Iso(day.AddDays(-10)));
        await controls.GetByLabel("To").FillAsync(Iso(day.AddDays(-5)));
        await controls.GetByRole(AriaRole.Button, new() { Name = "Show" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("inspection-problem")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("inspection-summary")).ToContainTextAsync(InspectionDay(day.AddDays(-10)));
        await Assertions.Expect(page.GetByTestId("inspection-incidents-none")).ToHaveTextAsync("Every incident report in the period is signed by the family.");
        await Assertions.Expect(page.GetByTestId("inspection-sleep-none")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("inspection-attendance-none")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("inspection-credential")).ToHaveCountAsync(1);

        var educator = await SignedInAsync(educatorEmail);
        await Assertions.Expect(educator.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Inspection" })).ToHaveCountAsync(0);
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static string InspectionDay(DateOnly day) => Alaga.Web.Inspection.InspectionRules.Day(day);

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
