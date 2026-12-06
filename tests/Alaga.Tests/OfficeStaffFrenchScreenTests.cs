using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Localization;
using Alaga.Web.Planner;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.4, task 5c, in a real browser: a director whose account says French works on the
/// staff list, a staff member's credentials, the schedule with its ratio check, the planner and the
/// tablets page in French, while an English colleague sees the same schedule in English.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OfficeStaffFrenchScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task ADirectorInFrench_SeesStaffScheduleAndTabletsInFrench()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, $"Personnel{suffix}");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"personnel-director-{suffix}", Role.Director, organisation.Id, organisation.CentreId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);
        var monday = PlannerRules.MondayOf(today).AddDays(7);
        var graceId = Guid.NewGuid();
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var director = await db.Users.SingleAsync(u => u.Email == directorEmail);
            director.Language = "fr";
            var now = DateTimeOffset.UtcNow;
            var centre = await db.Centres.SingleAsync(c => c.Id == organisation.CentreId);
            centre.OpensAt = new TimeOnly(7, 0);
            centre.ClosesAt = new TimeOnly(18, 0);
            var room = new Room
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees",
                AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
            };
            db.Rooms.Add(room);
            // Six toddlers every weekday from 10:00 to 2:00: Busy Bees needs two staff then.
            foreach (var i in Enumerable.Range(1, 6))
            {
                var child = new Child
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id,
                    FirstName = $"Toddler{i}", LastName = "Check", DateOfBirth = today.AddMonths(-24), StartDate = today.AddMonths(-1), CreatedAtUtc = now,
                };
                db.Children.Add(child);
                var week = new ChildSchedule
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, StartsOn = today.AddMonths(-1), RecordedAtUtc = now, RecordedByName = "Test",
                };
                foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
                {
                    week.Set(day, (new TimeOnly(10, 0), new TimeOnly(14, 0)));
                }
                db.ChildSchedules.Add(week);
            }
            // Two educators with no credentials on file: both are flagged.
            foreach (var (id, name) in new[] { (graceId, "Grace Mensah"), (Guid.NewGuid(), "Liam Fraser") })
            {
                db.Staff.Add(new StaffMember
                {
                    Id = id, OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = name, Kind = StaffKind.Employee,
                    StartDate = new DateOnly(2024, 1, 8), CreatedAtUtc = now,
                });
            }
            await db.SaveChangesAsync();
        }

        var page = await SignedInAsync(directorEmail);
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr");

        // Staff: the summary, the credential alerts and the form.
        await page.GotoAsync(WebUrl("/app/staff"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Personnel");
        await Assertions.Expect(page.GetByTestId("staff-summary")).ToHaveTextAsync("2 membres du personnel actuels, 0 qualifiés.");
        await Assertions.Expect(page.GetByTestId("credential-summary")).ToHaveTextAsync(
            "2 membres du personnel ont un titre manquant, en retard ou à renouveler d'ici 30 jours.");
        await Assertions.Expect(page.GetByTestId("staff-credential-flag").First).ToHaveTextAsync("Secourisme : manquant");
        await Assertions.Expect(page.GetByRole(AriaRole.Columnheader, new() { Name = "Compte dans les ratios" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Ajouter un membre du personnel" })).ToBeVisibleAsync();

        // A staff member's credentials, and the checks on recording one.
        await page.GotoAsync(WebUrl($"/app/staff/{graceId}"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("staff-member-summary")).ToContainTextAsync("Employé à ");
        await Assertions.Expect(page.GetByTestId("staff-member-summary")).ToContainTextAsync("· Non qualifié");
        await Assertions.Expect(page.GetByTestId("credential-kind").First).ToHaveTextAsync("Inscription à l'Ordre des éducatrices et des éducateurs de la petite enfance");
        await page.GetByRole(AriaRole.Button, new() { Name = "Enregistrer le titre" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("credential-problems")).ToHaveTextAsync(
            "Entrez la date : certifié le.Entrez la date d'expiration du certificat, telle qu'elle y est imprimée.");

        // The schedule: a shift, and the ratio check in French.
        var mondayText = Languages.In(Languages.French, () => PlannerRules.Day(monday));
        await page.GotoAsync(WebUrl("/app/schedule"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Horaire");
        var check = page.GetByTestId("schedule-check");
        await Assertions.Expect(check.GetByTestId("schedule-check-summary")).ToHaveTextAsync("40 heures cette semaine ne respectent pas un ratio avec les quarts prévus :");
        var form = page.GetByTestId("schedule-form");
        await form.Locator("#schedule-staff").SelectOptionAsync(new SelectOptionValue { Label = "Grace Mensah" });
        await form.Locator("#schedule-day").SelectOptionAsync(new SelectOptionValue { Label = mondayText });
        await form.Locator("#schedule-room").SelectOptionAsync(new SelectOptionValue { Label = "Busy Bees" });
        await form.GetByLabel("Début").FillAsync("07:00");
        await form.GetByLabel("Fin", new() { Exact = true }).FillAsync("15:00");
        await form.GetByRole(AriaRole.Button, new() { Name = "Ajouter le quart" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("schedule-status")).ToHaveTextAsync($"Quart de Grace Mensah ajouté le {mondayText}.");
        await Assertions.Expect(page.GetByTestId("schedule-shift-text")).ToHaveTextAsync("Busy Bees, de 7 h 00 à 15 h 00, pause de 30 min");
        var ten = check.GetByRole(AriaRole.Cell, new() { Name = "Busy Bees, 10 h :", Exact = false });
        await Assertions.Expect(ten).ToHaveClassAsync("breach");
        await Assertions.Expect(ten).ToHaveTextAsync("6 / 1 sur 2");
        await Assertions.Expect(check.GetByTestId("schedule-check-problem").First).ToHaveTextAsync(
            $"{mondayText}, 10 h, dans Busy Bees. À 10 h 00 : Busy Bees a besoin de 2 membres du personnel pour 6 enfants; prévus à l'horaire : 1.");

        // The planner and the tablets.
        await page.GotoAsync(WebUrl("/app/planner"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Planification");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Ajouter à la planification" })).ToBeVisibleAsync();
        await page.GotoAsync(WebUrl("/app/tablets"));
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Tablettes des salles");
        await Assertions.Expect(page.GetByTestId("no-tablets")).ToHaveTextAsync("Aucune tablette enregistrée pour l'instant.");
        await Assertions.Expect(page.GetByTestId("pin-row").First).ToContainTextAsync("aucun NIP");

        // A colleague in English sees the same schedule in English.
        var colleagueEmail = await TestAccounts.CreateAccountAsync(fixture, $"personnel-colleague-{suffix}", Role.Director, organisation.Id, organisation.CentreId);
        var colleague = await SignedInAsync(colleagueEmail);
        await colleague.GotoAsync(WebUrl("/app/schedule"));
        await Assertions.Expect(colleague.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(colleague.GetByTestId("schedule-check-summary")).ToHaveTextAsync("40 hours this week break a ratio with the shifts planned:");
        await Assertions.Expect(colleague.GetByTestId("schedule-shift-text")).ToHaveTextAsync("Busy Bees, 7:00 AM to 3:00 PM, 30 min break");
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

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
