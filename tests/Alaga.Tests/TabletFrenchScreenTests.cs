using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.4, task 5, in a real browser: a classroom tablet switched to French. The lock
/// screen, a wrong PIN, the room screen's ratio warning, and the time clock are in French, while
/// the director who registered it keeps English.
/// </summary>
[Collection(AspireAppCollection.Name)]
public partial class TabletFrenchScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly string[] FirstNames = ["Ava", "Ben", "Cleo", "Dev", "Eli", "Fay"];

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
    public async Task ATabletSwitchedToFrench_ShowsTheLockScreenRoomAndTimeClockInFrench()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, $"Tablette{suffix}");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"tablette-director-{suffix}", Role.Director, organisation.Id, organisation.CentreId);
        await AddRoomChildrenAndStaffAsync(organisation);

        // The director, in English, sets Grace's PIN and registers this browser as a tablet.
        var tablet = await SignedInAsync(directorEmail);
        await tablet.GotoAsync(WebUrl("/app/tablets"));
        await tablet.GetByLabel("Staff member").SelectOptionAsync(new SelectOptionValue { Label = $"Grace Mensah ({organisation.CentreName})" });
        await tablet.GetByLabel("New PIN").FillAsync("2468");
        await tablet.GetByLabel("The same PIN again").FillAsync("2468");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Set PIN" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("tablets-status")).ToHaveTextAsync("PIN set.");
        await tablet.GetByLabel("Tablet name").FillAsync("Busy Bees tablet");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await tablet.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));
        await Assertions.Expect(tablet.GetByRole(AriaRole.Group, new() { Name = "Who are you?" })).ToBeVisibleAsync();

        // The lock screen's switch turns the tablet to French.
        await tablet.GetByTestId("language-choice").ClickAsync();
        await tablet.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/tablet");
        await Assertions.Expect(tablet.Locator("html")).ToHaveAttributeAsync("lang", "fr");
        await Assertions.Expect(tablet.GetByRole(AriaRole.Group, new() { Name = "Qui êtes-vous?" })).ToBeVisibleAsync();

        await UnlockAsync(tablet, "1111");
        await Assertions.Expect(tablet.GetByTestId("unlock-error")).ToHaveTextAsync("Ce NIP n'est pas le bon. Réessayez.");
        await UnlockAsync(tablet, "2468");
        await tablet.WaitForURLAsync(url => url.EndsWith("/tablet/home"));
        await Assertions.Expect(tablet.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(tablet.GetByTestId("tablet-name")).ToHaveTextAsync("Déverrouillée sur Busy Bees tablet");
        await Assertions.Expect(tablet.GetByRole(AriaRole.Button, new() { Name = "Verrouiller", Exact = true })).ToBeVisibleAsync();

        // The room screen: five toddlers with one educator are at the limit; the sixth is over ratio.
        await Assertions.Expect(tablet.GetByTestId("ratio-rule")).ToHaveTextAsync("Ratio « tout-petits » 1:5, groupes d'au plus 15");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Entrer dans Busy Bees" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("staff-in-room")).ToContainTextAsync("Grace Mensah");
        foreach (var name in FirstNames.Take(5))
        {
            await tablet.GetByRole(AriaRole.Button, new() { Name = $"Enregistrer l'arrivée de {name} Tester" }).ClickAsync();
        }
        await Assertions.Expect(tablet.GetByTestId("ratio-summary")).ToHaveTextAsync("5 enfants ici · 1 membre du personnel compté · 1 requis");
        await Assertions.Expect(tablet.GetByTestId("ratio-full")).ToHaveTextAsync(
            "À la limite : un enfant de plus demande un autre membre du personnel ou un groupe plus petit.");
        await tablet.GetByRole(AriaRole.Button, new() { Name = "Enregistrer l'arrivée de Fay Tester" }).ClickAsync();
        await Assertions.Expect(tablet.GetByTestId("ratio-warning")).ToContainTextAsync("Ratio dépassé.");
        await Assertions.Expect(tablet.GetByTestId("ratio-warning")).ToContainTextAsync(
            "Busy Bees a besoin de 2 membres du personnel pour 6 enfants; présents en salle : 1.");

        // The time clock.
        var clock = tablet.GetByTestId("time-clock");
        await Assertions.Expect(clock.GetByTestId("time-clock-state")).ToHaveTextAsync("Départ pointé");
        await clock.GetByRole(AriaRole.Button, new() { Name = "Pointer l'arrivée" }).ClickAsync();
        await Assertions.Expect(clock.GetByTestId("time-clock-message")).ToHaveTextAsync(ClockedInMessage());
        await Assertions.Expect(clock.GetByTestId("time-clock-state")).ToHaveTextAsync(ClockedInState());
        await Assertions.Expect(clock.GetByRole(AriaRole.Button)).ToHaveTextAsync(["Commencer une pause", "Pointer le départ"]);
        await clock.GetByRole(AriaRole.Button, new() { Name = "Pointer le départ" }).ClickAsync();
        await Assertions.Expect(clock.GetByTestId("time-clock-state")).ToHaveTextAsync("Départ pointé");

        // Time off: the form's check is in French.
        var timeOff = tablet.GetByTestId("time-off");
        await timeOff.Locator("summary").ClickAsync();
        await Assertions.Expect(timeOff.GetByTestId("time-off-none")).ToHaveTextAsync("Vous n'avez demandé aucun congé à venir.");
        await timeOff.GetByRole(AriaRole.Button, new() { Name = "Demander un congé" }).ClickAsync();
        await Assertions.Expect(timeOff.GetByTestId("time-off-problems")).ToContainTextAsync("Choisissez le premier jour de congé.");

        // The director's own sign-in elsewhere is still in English.
        var office = await SignedInAsync(directorEmail);
        await Assertions.Expect(office.Locator("html")).ToHaveAttributeAsync("lang", "en");
    }

    [GeneratedRegex(@"^Arrivée pointée à \d{1,2}\u00a0h\u00a0\d{2}\.$")]
    private static partial Regex ClockedInMessage();

    [GeneratedRegex(@"^Arrivée pointée depuis \d{1,2}\u00a0h\u00a0\d{2}$")]
    private static partial Regex ClockedInState();

    private static async Task UnlockAsync(IPage page, string pin)
    {
        await page.GetByLabel("Grace Mensah").CheckAsync();
        await page.GetByLabel("Votre NIP").FillAsync(pin);
        await page.GetByRole(AriaRole.Button, new() { Name = "Déverrouiller" }).ClickAsync();
        await page.WaitForLoadStateAsync();
    }

    /// <summary>Busy Bees, a toddler room, with six toddlers; Grace on staff.</summary>
    private async Task AddRoomChildrenAndStaffAsync(TestOrganisation organisation)
    {
        var now = DateTimeOffset.UtcNow;
        var busyBees = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
        };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Rooms.Add(busyBees);
        // Twenty months old today: a toddler whatever day the test runs.
        var born = DateOnly.FromDateTime(DateTime.Today.AddMonths(-20));
        foreach (var name in FirstNames)
        {
            db.Children.Add(new Child
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = busyBees.Id,
                FirstName = name, LastName = "Tester", DateOfBirth = born, CreatedAtUtc = now,
            });
        }
        db.Staff.Add(new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = "Grace Mensah",
            Kind = StaffKind.Employee, CreatedAtUtc = now,
        });
        await db.SaveChangesAsync();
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
