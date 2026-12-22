using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Planner;
using Alaga.Web.Schedule;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 7, in a real browser: an owner with a centre in Ontario and one in Calgary
/// records Calgary's staff with Alberta's kinds and levels, and sees each person's dates and what the
/// centre as a whole is missing; the schedule lists when someone who must be on duty isn't there; and
/// the classroom tablet says when too few of the staff are certified, and who may not be alone yet.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AlbertaStaffScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Alberta = TimeZoneInfo.FindSystemTimeZoneById("America/Edmonton");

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

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Alberta).DateTime);

    private static string Day(DateOnly day) => day.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A Calgary centre, open 7 to 6, with one room, beside the organisation's Ontario centre.</summary>
    private async Task<(Guid CentreId, Guid RoomId)> AddCalgaryAsync(TestOrganisation organisation, string roomName, AgeGroup ageGroup)
    {
        var now = DateTimeOffset.UtcNow;
        var centre = new Centre
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = "Calgary", Province = Provinces.Alberta, TimeZoneId = Alberta.Id,
            OpensAt = new TimeOnly(7, 0), ClosesAt = new TimeOnly(18, 0), CreatedAtUtc = now,
        };
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = roomName, AgeGroup = ageGroup, LicensedCapacity = 16, CreatedAtUtc = now,
        };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(centre, room);
        await db.SaveChangesAsync();
        return (centre.Id, room.Id);
    }

    private static StaffMember Member(TestOrganisation organisation, Guid centreId, string name, StaffKind kind, StaffQualification qualification, DateOnly start) => new()
    {
        Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centreId, FullName = name, Kind = kind, Qualification = qualification,
        QualificationReference = "EC-1", StartDate = start, CreatedAtUtc = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task TheStaffPages_FollowTheProvinceOfTheCentreChosen()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Albertastaff");
        await AddCalgaryAsync(organisation, "Bears", AgeGroup.DayCare3Years);
        var page = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/staff");

        // The lists are the chosen centre's province's, and a choice the other hasn't got goes back to the first.
        var centre = page.GetByLabel("Centre", new() { Exact = true });
        var kind = page.GetByLabel("Kind of staff");
        var qualification = page.GetByLabel("Qualification");
        var standsIn = page.GetByLabel("Takes the program supervisor's place while they are away");
        await centre.SelectOptionAsync(new SelectOptionValue { Label = "Calgary" });
        await Assertions.Expect(kind.Locator("option")).ToHaveTextAsync(
            ["Employee", "Program supervisor", "Student or volunteer (not an employee)", "Parent volunteer (preschool care)", "Other staff, such as a cook"]);
        await Assertions.Expect(qualification.Locator("option")).ToHaveTextAsync(
            ["Not certified", "Level 1 early childhood educator", "Level 2 early childhood educator", "Level 3 early childhood educator"]);
        await qualification.SelectOptionAsync("EarlyChildhoodEducatorLevel2");
        await Assertions.Expect(page.GetByLabel("Certificate number")).ToBeVisibleAsync();
        await Assertions.Expect(standsIn).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByLabel("Turns 18 on")).ToBeVisibleAsync();
        await centre.SelectOptionAsync(new SelectOptionValue { Label = organisation.CentreName });
        await Assertions.Expect(kind.Locator("option")).ToHaveCountAsync(7);
        await Assertions.Expect(qualification).ToHaveValueAsync("None");
        await Assertions.Expect(qualification.Locator("option")).ToHaveCountAsync(6);
        await Assertions.Expect(page.GetByLabel("Certificate number")).ToHaveCountAsync(0);
        await Assertions.Expect(standsIn).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByLabel("Turns 18 on")).ToHaveCountAsync(0);

        // Three of Calgary's staff. Only a staff member below the supervisor can take their place.
        await centre.SelectOptionAsync(new SelectOptionValue { Label = "Calgary" });
        await page.GetByLabel("Full name").FillAsync("Grace Mensah");
        await qualification.SelectOptionAsync("EarlyChildhoodEducatorLevel2");
        await page.GetByLabel("Certificate number").FillAsync("EC-20417");
        await standsIn.CheckAsync();
        await page.GetByLabel("First day").FillAsync("2024-01-08");
        await SaveAsync("Grace Mensah");
        await page.GetByLabel("Full name").FillAsync("Sam Rivera");
        await page.GetByLabel("First day").FillAsync($"{Today:yyyy-MM-dd}");
        await SaveAsync("Sam Rivera");
        await page.GetByLabel("Full name").FillAsync("Noor Ali");
        await page.GetByLabel("First day").FillAsync($"{Today:yyyy-MM-dd}");
        await page.GetByLabel("Turns 18 on").FillAsync($"{Today.AddYears(3):yyyy-MM-dd}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add staff member" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("staff-error")).ToHaveTextAsync(
            "An educator is 16 or older (Alta. Reg. 143/2008, Schedule 1, s. 1). Check the day they turn 18, or choose another kind of staff.");
        await kind.SelectOptionAsync("StudentOrVolunteer");
        await Assertions.Expect(standsIn).ToHaveCountAsync(0);
        await SaveAsync("Noor Ali");

        var calgary = page.GetByTestId("centre-staff").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Calgary" }) });
        await Assertions.Expect(calgary.GetByTestId("staff-summary")).ToHaveTextAsync("3 current staff: 0 at Level 3, 1 at Level 2, 0 at Level 1.");
        await Assertions.Expect(calgary.GetByTestId("staffing-line")).ToHaveTextAsync(
        [
            "No program supervisor at Level 3 is on staff. Daycare and out-of-school care must employ one (Alta. Reg. 143/2008, Schedule 1, s. 26(1) and (3)).",
            "First aid: valid certificates on file for 0 of 2 educators; at least 1 needed (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(b)).",
        ]);
        await Assertions.Expect(calgary.GetByTestId("staff-row").Filter(new() { HasText = "Grace Mensah" }).Locator("td")).ToHaveTextAsync(
            ["Grace Mensah", "Employee · Takes the supervisor's place", "Yes", "✓ Level 2 early childhood educator · EC-20417", "Record check: overdue", "", "Since Jan 8, 2024", "Change"]);

        // Sam's page has the dates that follow from the first day.
        await calgary.GetByRole(AriaRole.Link, new() { Name = "Sam Rivera" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("staff-member-summary")).ToHaveTextAsync("Employee at Calgary · Not certified");
        await Assertions.Expect(page.GetByTestId("credential-kind")).ToHaveTextAsync(
            ["Early childhood educator certificate", "First aid certificate", "Criminal record check with a vulnerable sector search"]);
        await Assertions.Expect(page.GetByTestId("credential-state")).ToHaveTextAsync(
        [
            $"Not certified yet. Level 1 is due by {Day(Today.AddMonths(6))}, six months after the first day. Until they have it, they may not be alone with children (Alta. Reg. 143/2008, Schedule 1, ss. 29(2) and 30.2(2)).",
            "None on file. Not everyone needs one: at least one in two educators does (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(b)).",
            $"None on file. Due by {Day(Today.AddDays(56))}, eight weeks after the first day. Until it is in, they may not be alone with children (Alta. Reg. 143/2008, Schedule 1, s. 25(2)).",
        ]);

        // A certificate's expiry is optional; a check has none, and the page says when the next is due.
        var credential = page.Locator("#credential-kind");
        await Assertions.Expect(credential.Locator("option")).ToHaveCountAsync(3);
        await credential.SelectOptionAsync("EceCertificate");
        await Assertions.Expect(page.GetByLabel("Expires on (if it has one)")).ToBeVisibleAsync();
        await credential.SelectOptionAsync("VulnerableSectorCheck");
        await page.GetByLabel("Date of the check").FillAsync($"{Today.AddMonths(-7):yyyy-MM-dd}");
        await page.GetByLabel("Date of the check").BlurAsync();
        await Assertions.Expect(page.GetByTestId("credential-next-due")).ToHaveTextAsync(
            "A check has to be dated no more than six months before the first day (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(a)).");
        await page.GetByLabel("Date of the check").FillAsync($"{Today.AddDays(-20):yyyy-MM-dd}");
        await page.GetByLabel("Date of the check").BlurAsync();
        var next = Day(Today.AddDays(-20).AddYears(3));
        await Assertions.Expect(page.GetByTestId("credential-next-due")).ToHaveTextAsync($"A new check will be due by {next} (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(a)).");
        await page.GetByRole(AriaRole.Button, new() { Name = "Record the credential" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("credential-status")).ToHaveTextAsync("Recorded for Sam Rivera: Criminal record check with a vulnerable sector search.");
        await Assertions.Expect(page.GetByTestId("credential-state").Last).ToHaveTextAsync($"Dated {Day(Today.AddDays(-20))}; a new check is due by {next}.");

        // The same in French, with the citations as they are.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.Users.SingleAsync(u => u.Email == organisation.OwnerEmail)).Language = "fr";
            await db.SaveChangesAsync();
        }
        var french = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(french, "/app/staff");
        calgary = french.GetByTestId("centre-staff").Filter(new() { Has = french.GetByRole(AriaRole.Heading, new() { Name = "Calgary" }) });
        await Assertions.Expect(calgary.GetByTestId("staff-summary")).ToHaveTextAsync("3 membres du personnel actuels : 0 au niveau 3, 1 au niveau 2, 0 au niveau 1.");
        await Assertions.Expect(calgary.GetByTestId("staff-row").Filter(new() { HasText = "Grace Mensah" })).ToContainTextAsync("Éducateur de la petite enfance de niveau 2");
        await Assertions.Expect(calgary.GetByTestId("staffing-line").First).ToContainTextAsync("Alta. Reg. 143/2008, Schedule 1, s. 26(1)");
        await calgary.GetByRole(AriaRole.Link, new() { Name = "Sam Rivera" }).ClickAsync();
        await Assertions.Expect(french.GetByTestId("credential-kind")).ToHaveTextAsync(
            ["Certificat d'éducateur de la petite enfance", "Certificat de secourisme", "Vérification du casier judiciaire, y compris en vue d'un travail auprès de personnes vulnérables"]);

        async Task SaveAsync(string name)
        {
            await page.GetByRole(AriaRole.Button, new() { Name = "Add staff member" }).ClickAsync();
            await Assertions.Expect(page.GetByTestId("staff-status")).ToHaveTextAsync($"Saved {name}.");
        }
    }

    /// <summary>
    /// Six children come to Bears every weekday from 10:00 to 2:00. Ben, at Level 1, isn't enough on
    /// his own; Ann, at Level 2 with first aid, who takes the supervisor's place, puts Monday right.
    /// </summary>
    [Fact]
    public async Task TheSchedule_ListsWhenSomeoneWhoMustBeOnDutyIsMissing()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Albertaduty");
        var (centreId, roomId) = await AddCalgaryAsync(organisation, "Bears", AgeGroup.DayCare3Years);
        var monday = PlannerRules.MondayOf(Today).AddDays(7);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            foreach (var i in Enumerable.Range(1, 6))
            {
                var child = new Child
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centreId, RoomId = roomId, FirstName = $"Child{i}", LastName = "Bear",
                    DateOfBirth = Today.AddMonths(-42), StartDate = Today.AddMonths(-1), CreatedAtUtc = DateTimeOffset.UtcNow,
                };
                var week = new ChildSchedule
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, StartsOn = Today.AddMonths(-1), RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Test",
                };
                foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
                {
                    week.Set(day, (new TimeOnly(10, 0), new TimeOnly(14, 0)));
                }
                db.AddRange(child, week);
            }
            var ann = Member(organisation, centreId, "Ann Low", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2, new(2024, 1, 8));
            ann.StandsInForSupervisor = true;
            db.AddRange(ann, Member(organisation, centreId, "Ben Low", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel1, new(2024, 1, 8)),
                Member(organisation, organisation.CentreId, "Olga Low", StaffKind.Employee, StaffQualification.RegisteredEarlyChildhoodEducator, new(2024, 1, 8)), new StaffCredential
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, StaffMemberId = ann.Id, Kind = StaffCredentialKind.FirstAid, IssuedOn = Today.AddYears(-1),
                ExpiresOn = Today.AddYears(2), RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Test",
            });
            await db.SaveChangesAsync();
        }

        var page = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/schedule");
        // Ontario's centre has no such rules, so nothing is said about them.
        await page.Locator("#schedule-centre").SelectOptionAsync(new SelectOptionValue { Label = organisation.CentreName });
        await Assertions.Expect(page.GetByTestId("schedule-form")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("schedule-duty")).ToHaveCountAsync(0);

        await page.Locator("#schedule-centre").SelectOptionAsync(new SelectOptionValue { Label = "Calgary" });
        await Assertions.Expect(page.GetByTestId("schedule-form")).ToBeVisibleAsync();
        var duty = page.GetByTestId("schedule-duty");
        const string NoSupervisor = "Neither the program supervisor nor anyone designated to take their place is on duty. Alta. Reg. 143/2008, Schedule 1, s. 26(1) to (4).";
        const string NoFirstAid = "No staff member with a valid first aid certificate on file is on duty. Alta. Reg. 143/2008, Schedule 1, s. 25(3).";
        await Assertions.Expect(duty.GetByTestId("schedule-duty-summary")).ToHaveTextAsync("At these times, someone who must be on duty isn't scheduled:");
        // Two for each of the five days.
        await Assertions.Expect(duty.GetByTestId("schedule-duty-gap")).ToHaveCountAsync(10);
        await Assertions.Expect(duty.GetByTestId("schedule-duty-gap").Nth(0)).ToHaveTextAsync($"{PlannerRules.Day(monday)}, 10:00 AM to 2:00 PM. {NoSupervisor}");
        await Assertions.Expect(duty.GetByTestId("schedule-duty-gap").Nth(1)).ToHaveTextAsync($"{PlannerRules.Day(monday)}, 10:00 AM to 2:00 PM. {NoFirstAid}");

        // Ben alone: the daycare has nobody at Level 2, too.
        await AddShiftAsync("Ben Low", "09:00", "15:00");
        await Assertions.Expect(duty.GetByTestId("schedule-duty-gap")).ToHaveCountAsync(11);
        await Assertions.Expect(duty).ToContainTextAsync(
            $"{PlannerRules.Day(monday)}, 10:00 AM to 2:00 PM. Daycare has 0 of its 1 staff on duty at Level 2 or higher, and needs 1 (one in 3, from 8:30 AM to 4:30 PM). Alta. Reg. 143/2008, Schedule 1, s. 30(a).");
        await Assertions.Expect(duty.Locator("caption")).ToHaveTextAsync(PlannerRules.Day(monday));
        var share = duty.GetByRole(AriaRole.Cell, new() { Name = "Daycare: Level 2 or higher, 10 AM: 0 scheduled, 1 needed." });
        await Assertions.Expect(share).ToHaveTextAsync("0 of 1");
        await Assertions.Expect(share).ToHaveClassAsync("breach");
        await Assertions.Expect(duty.GetByRole(AriaRole.Cell, new() { Name = "Daycare: Level 2 or higher, 9 AM: not needed." })).ToHaveTextAsync("–");

        // Ann beside him until 1:00 leaves the last hour; until 3:00, Monday is clear.
        await AddShiftAsync("Ann Low", "09:00", "13:00");
        await Assertions.Expect(duty.GetByTestId("schedule-duty-gap").Nth(0)).ToContainTextAsync($"{PlannerRules.Day(monday)}, 1:00 PM to 2:00 PM.");
        await AddShiftAsync("Ann Low", "13:00", "15:00");
        await Assertions.Expect(duty.GetByTestId("schedule-duty-gap")).ToHaveCountAsync(8);
        await Assertions.Expect(duty.GetByTestId("schedule-duty-gap").Nth(0)).ToContainTextAsync(PlannerRules.Day(monday.AddDays(1)));
        await Assertions.Expect(duty.Locator("td.breach")).ToHaveCountAsync(0);
        await Assertions.Expect(duty.GetByRole(AriaRole.Cell, new() { Name = "Supervisor, or someone in their place, 10 AM: 1 scheduled, 1 needed." })).ToHaveTextAsync("1");

        async Task AddShiftAsync(string name, string starts, string ends)
        {
            var form = page.GetByTestId("schedule-form");
            await form.Locator("#schedule-staff").SelectOptionAsync(new SelectOptionValue { Label = name });
            await form.Locator("#schedule-day").SelectOptionAsync(new SelectOptionValue { Label = PlannerRules.Day(monday) });
            await form.Locator("#schedule-room").SelectOptionAsync(new SelectOptionValue { Label = "Bears" });
            await form.GetByLabel("Starts").FillAsync(starts);
            await form.GetByLabel("Ends").FillAsync(ends);
            await form.GetByRole(AriaRole.Button, new() { Name = "Add the shift" }).ClickAsync();
            // The status reads the same for two shifts of one person, so wait for the shift itself.
            await Assertions.Expect(page.GetByTestId("schedule-shift-text").Filter(new() { HasText = $"Bears, {ScheduleRules.Time(TimeOnly.Parse(starts))} to {ScheduleRules.Time(TimeOnly.Parse(ends))}" }))
                .ToHaveCountAsync(1);
        }
    }

    /// <summary>
    /// In the out-of-school room one in four of the staff on duty is at Level 2 or higher at any hour,
    /// so the test runs at any time of day. Eli started this week and has brought no record check yet.
    /// </summary>
    [Fact]
    public async Task TheTablet_SaysWhenTooFewAreCertified_AndWhoMayNotBeAloneYet()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Albertatabletstaff");
        var (centreId, roomId) = await AddCalgaryAsync(organisation, "Homework club", AgeGroup.OutOfSchoolCare);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.AddRange(
                Member(organisation, centreId, "Eli Low", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel1, Today.AddDays(-3)),
                Member(organisation, centreId, "Ann Low", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2, new(2024, 1, 8)),
                new Child
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centreId, RoomId = roomId, FirstName = "Ava", LastName = "Tester",
                    DateOfBirth = Today.AddYears(-8), CreatedAtUtc = DateTimeOffset.UtcNow,
                });
            await db.SaveChangesAsync();
        }
        var director = await TestAccounts.CreateAccountAsync(fixture, "alberta-duty-director", Role.Director, organisation.Id, centreId);
        var page = await SignedInPageAsync(director);
        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Staff member").SelectOptionAsync(new SelectOptionValue { Label = "Eli Low (Calgary)" });
        await page.GetByLabel("New PIN").FillAsync("2468");
        await page.GetByLabel("The same PIN again").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Set PIN" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("tablets-status")).ToHaveTextAsync("PIN set.");
        await page.GetByLabel("Tablet name").FillAsync("Homework tablet");
        await page.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));
        await page.GetByLabel("Eli Low").CheckAsync();
        await page.GetByLabel("Your PIN").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet/home"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();

        // Nobody is told anything until a child is there.
        await SignInAsync("Eli Low");
        await Assertions.Expect(page.GetByTestId("staffing-warning")).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Button, new() { Name = "Check in Ava Tester" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("staffing-warning")).ToHaveTextAsync(
            "Out-of-school care has 0 of its 1 staff on duty at Level 2 or higher, and needs 1 (one in 4). Alta. Reg. 143/2008, Schedule 1, s. 30.1(a).");
        var alone = page.GetByTestId("ratio-note").Filter(new() { HasText = "Eli Low may not be alone with the children yet: another staff member has to supervise this room too." });
        await Assertions.Expect(alone).ToHaveCountAsync(1);

        // Ann comes in: both are put right.
        await SignInAsync("Ann Low");
        await Assertions.Expect(page.GetByTestId("staffing-warning")).ToHaveCountAsync(0);
        await Assertions.Expect(alone).ToHaveCountAsync(0);

        async Task SignInAsync(string name)
        {
            await page.Locator("#staff-sign-in").SelectOptionAsync(new SelectOptionValue { Label = name });
            await page.GetByRole(AriaRole.Button, new() { Name = "Sign in to Homework club" }).ClickAsync();
            await Assertions.Expect(page.GetByTestId("staff-in-room").Filter(new() { HasText = name })).ToHaveCountAsync(1);
        }
    }

    private async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(WebUrl(path));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
    }

    private async Task<IPage> SignedInPageAsync(string email)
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
