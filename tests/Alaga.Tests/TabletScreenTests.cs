using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Tablets;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.2, task 4: classroom tablets in a real browser. A director sets a staff PIN and
/// registers the device as a tablet; a staff member unlocks it with their PIN, can't reach the
/// office screens, and locks it again; five wrong PINs lock them out until a director clears it;
/// revoking the tablet ends its use.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class TabletScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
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
    public async Task Director_RegistersATablet_StaffUnlockWithTheirPin_AndADirectorClearsALockoutAndRevokesIt()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Tableting");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "tableting-director", Role.Director, organisation.Id, organisation.CentreId);
        await AddStaffAsync(organisation, "Grace Mensah", "Jordan Lee");

        // The director sets Grace's PIN; a mistyped second copy is refused first.
        var device = await SignedInPageAsync(directorEmail);
        await device.GetByTestId("menu").GetByRole(AriaRole.Link, new() { Name = "Tablets" }).ClickAsync();
        await device.WaitForURLAsync(url => url.EndsWith("/app/tablets"));
        await Assertions.Expect(device.GetByTestId("no-tablets")).ToBeVisibleAsync();
        await Assertions.Expect(device.GetByTestId("pin-row")).ToHaveTextAsync([
            "Grace Mensah, Tableting Main: no PIN", "Jordan Lee, Tableting Main: no PIN",
        ]);
        await SetPinAsync(device, "Grace Mensah", "2468", "2486");
        await Assertions.Expect(device.GetByTestId("tablets-error")).ToHaveTextAsync("The two PINs don't match. Type the same PIN twice.");
        await SetPinAsync(device, "Grace Mensah", "12", "12");
        await Assertions.Expect(device.GetByTestId("tablets-error")).ToHaveTextAsync("A PIN is 4 to 6 digits.");
        await SetPinAsync(device, "Grace Mensah", "2468", "2468");
        await Assertions.Expect(device.GetByTestId("tablets-status")).ToHaveTextAsync("PIN set.");
        await Assertions.Expect(device.GetByTestId("pin-row").First).ToHaveTextAsync("Grace Mensah, Tableting Main: PIN set");

        // Registering this device signs the director out here and shows the lock screen.
        await device.GetByLabel("Tablet name").FillAsync("Busy Bees tablet");
        await device.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await device.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));
        await Assertions.Expect(device.GetByTestId("tablet-registered")).ToBeVisibleAsync();
        await Assertions.Expect(device.GetByRole(AriaRole.Heading, new() { Name = "Busy Bees tablet" })).ToBeVisibleAsync();
        await Assertions.Expect(device.GetByTestId("tablet-centre")).ToHaveTextAsync("Tableting Main");
        var cookies = await device.Context.CookiesAsync();
        Assert.Contains(cookies, c => c.Name == TabletAuthentication.DeviceCookie && c.HttpOnly);
        await device.GotoAsync(WebUrl("/app/tablets"));
        await device.WaitForURLAsync(url => url.Contains("/signin"));

        // Only staff with a PIN are listed. Grace unlocks with hers after one wrong try.
        await device.GotoAsync(WebUrl("/tablet"));
        await Assertions.Expect(device.Locator("label.person")).ToHaveTextAsync(["Grace Mensah"]);
        await UnlockAsync(device, "Grace Mensah", "1111");
        await Assertions.Expect(device.GetByTestId("unlock-error")).ToHaveTextAsync("That PIN isn't right. Try again.");
        await UnlockAsync(device, "Grace Mensah", "2468");
        await device.WaitForURLAsync(url => url.EndsWith("/tablet/home"));
        await Assertions.Expect(device.GetByTestId("tablet-unlocked-as")).ToHaveTextAsync("Grace Mensah");
        await Assertions.Expect(device.GetByTestId("tablet-name")).ToHaveTextAsync("Unlocked on Busy Bees tablet");

        // An unlocked tablet can't open the office screens, even the ones any signed-in person sees.
        foreach (var path in new[] { "/app", "/app/children", "/app/tablets", "/app/account/passkeys" })
        {
            await device.GotoAsync(WebUrl(path));
            await device.WaitForURLAsync(url => url.Contains("/tablet/home"));
            await Assertions.Expect(device.GetByTestId("tablet-unlocked-as")).ToHaveTextAsync("Grace Mensah");
            await Assertions.Expect(device.GetByTestId("menu")).ToHaveCountAsync(0);
        }

        // Lock works as soon as the page is drawn, while what needs the page to answer waits until it does.
        // It ends the session but the device stays a tablet.
        using (var answers = await HeldAnswers.ForNextPageAsync(device))
        {
            await device.ReloadAsync();
            await answers.AskedAsync();
            await Assertions.Expect(device.Locator("main[data-render-mode=waking]")).ToBeVisibleAsync();
            await Assertions.Expect(device.GetByTestId("time-clock").GetByRole(AriaRole.Button).First).ToHaveCSSAsync("pointer-events", "none");
            await Assertions.Expect(device.GetByTestId("time-off").Locator("summary")).ToHaveCSSAsync("pointer-events", "none");
            await device.GetByRole(AriaRole.Button, new() { Name = "Lock", Exact = true }).ClickAsync();
            await device.WaitForURLAsync(url => url.EndsWith("/tablet?locked=true"));
        }
        await Assertions.Expect(device.GetByTestId("tablet-locked")).ToBeVisibleAsync();
        await device.GotoAsync(WebUrl("/tablet/home"));
        await device.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/tablet");

        // Five wrong PINs lock Grace out on this tablet; even her right PIN is refused then.
        for (var i = 0; i < TabletRules.MaxWrongPins; i++)
        {
            await UnlockAsync(device, "Grace Mensah", "0000");
        }
        await Assertions.Expect(device.GetByTestId("unlock-error")).ToHaveTextAsync(TabletRules.LockedOutMessage);
        await UnlockAsync(device, "Grace Mensah", "2468");
        await Assertions.Expect(device.GetByTestId("unlock-error")).ToHaveTextAsync(TabletRules.LockedOutMessage);

        // A director, in the office, sees the lockout and clears it; Grace's PIN works again.
        var office = await SignedInPageAsync(directorEmail);
        await office.GotoAsync(WebUrl("/app/tablets"));
        await Assertions.Expect(office.GetByTestId("lockout")).ToContainTextAsync("Grace Mensah on Busy Bees tablet");
        await Assertions.Expect(office.GetByTestId("tablet-row").Locator("td").First).ToHaveTextAsync("Busy Bees tablet");
        await Assertions.Expect(office.GetByTestId("tablet-status")).ToHaveTextAsync("In use");
        await office.GetByRole(AriaRole.Button, new() { Name = "Clear lockout" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("tablets-status")).ToHaveTextAsync("Lockout cleared. They can try their PIN again now.");
        await Assertions.Expect(office.GetByTestId("lockout")).ToHaveCountAsync(0);
        await UnlockAsync(device, "Grace Mensah", "2468");
        await device.WaitForURLAsync(url => url.EndsWith("/tablet/home"));

        // QA BUG-007: revoking asks first; "No, keep it" leaves the tablet in use.
        await office.GetByRole(AriaRole.Button, new() { Name = "Revoke Busy Bees tablet" }).ClickAsync();
        var confirm = office.GetByTestId("revoke-confirm");
        await Assertions.Expect(confirm).ToContainTextAsync("Revoke Busy Bees tablet? Staff can't unlock it any more, and only a director at the tablet can register it again.");
        await Assertions.Expect(office.GetByTestId("tablet-status")).ToHaveTextAsync("In use");
        await confirm.GetByRole(AriaRole.Link, new() { Name = "No, keep it" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("revoke-confirm")).ToHaveCountAsync(0);
        await Assertions.Expect(office.GetByTestId("tablet-status")).ToHaveTextAsync("In use");
        await device.ReloadAsync();
        await device.WaitForURLAsync(url => url.EndsWith("/tablet/home"));

        // Revoking the tablet ends Grace's session there and the device is no longer a tablet.
        await office.GetByRole(AriaRole.Button, new() { Name = "Revoke Busy Bees tablet" }).ClickAsync();
        await office.GetByTestId("revoke-confirm").GetByRole(AriaRole.Button, new() { Name = "Yes, revoke it" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("tablets-status")).ToHaveTextAsync("Tablet revoked. It can't be unlocked any more.");
        await Assertions.Expect(office.GetByTestId("tablet-status")).ToContainTextAsync("Revoked");
        await device.ReloadAsync();
        await device.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/tablet");
        await Assertions.Expect(device.GetByTestId("not-a-tablet")).ToBeVisibleAsync();

        // The audit log tells the story in plain words.
        await office.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(office.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        var log = office.GetByTestId("audit-log");
        await Assertions.Expect(log).ToContainTextAsync("Tablet PIN set");
        await Assertions.Expect(log).ToContainTextAsync("Added classroom tablet Busy Bees tablet");
        await Assertions.Expect(log).ToContainTextAsync("Tablet: Grace Mensah unlocked Busy Bees tablet");
        await Assertions.Expect(log).ToContainTextAsync("Tablet: wrong PIN for Grace Mensah on Busy Bees tablet");
        await Assertions.Expect(log).ToContainTextAsync("Tablet: lockout cleared for Grace Mensah on Busy Bees tablet");
        await Assertions.Expect(log).ToContainTextAsync("Revoked: it can no longer be used");
    }

    [Fact]
    public async Task ADeviceThatWasNeverRegistered_IsNotATablet()
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl("/tablet"));
        await Assertions.Expect(page.GetByTestId("not-a-tablet")).ToBeVisibleAsync();
        await page.GotoAsync(WebUrl("/tablet/home"));
        await page.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/tablet");
        await Assertions.Expect(page.GetByTestId("not-a-tablet")).ToBeVisibleAsync();
    }

    private async Task AddStaffAsync(TestOrganisation organisation, params string[] names)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        foreach (var name in names)
        {
            db.Staff.Add(new StaffMember
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = name,
                Kind = StaffKind.Employee, CreatedAtUtc = DateTimeOffset.UtcNow,
            });
        }
        await db.SaveChangesAsync();
    }

    private static async Task SetPinAsync(IPage page, string name, string pin, string again)
    {
        await page.GetByLabel("Staff member").SelectOptionAsync(new SelectOptionValue { Label = $"{name} (Tableting Main)" });
        await page.GetByLabel("New PIN").FillAsync(pin);
        await page.GetByLabel("The same PIN again").FillAsync(again);
        await page.GetByRole(AriaRole.Button, new() { Name = "Set PIN" }).ClickAsync();
        await page.WaitForLoadStateAsync();
    }

    private static async Task UnlockAsync(IPage page, string name, string pin)
    {
        await page.GetByLabel(name).CheckAsync();
        await page.GetByLabel("Your PIN").FillAsync(pin);
        await page.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
        await page.WaitForLoadStateAsync();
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
