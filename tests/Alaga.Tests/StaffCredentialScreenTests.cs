using System.Globalization;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.3, task 1, in a real browser, in an organisation of its own. The director opens Staff
/// and then Grace Mensah: her credentials show none on file. They're told what a first aid
/// certificate needs, record one that expires in 20 days (due soon), and a vulnerable sector check,
/// which shows when the next is due. An educator of the same centre can't open the page, and the
/// audit log has the credentials.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class StaffCredentialScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheDirector_RecordsGracesCredentials_AndAnEducatorCantSeeThem()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Credentials");
        var graceId = Guid.NewGuid();
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            db.Staff.Add(new StaffMember
            {
                Id = graceId, OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = "Grace Mensah", Kind = StaffKind.Employee,
                Qualification = StaffQualification.RegisteredEarlyChildhoodEducator, StartDate = new DateOnly(2024, 1, 8), CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "credentials-director", Role.Director, organisation.Id, organisation.CentreId);
        var educatorEmail = await TestAccounts.CreateAccountAsync(fixture, "credentials-educator", Role.Educator, organisation.Id, organisation.CentreId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);

        var page = await SignedInAsync(directorEmail);
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.GetByRole(AriaRole.Navigation, new() { Name = "Main menu" }).GetByRole(AriaRole.Link, new() { Name = "Staff" }).ClickAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Staff");
        await page.GetByTestId("staff-name").Filter(new() { HasText = "Grace Mensah" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("staff-member-name")).ToHaveTextAsync("Grace Mensah");
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();

        var section = page.GetByTestId("staff-credentials");
        ILocator Credential(string name) => section.GetByRole(AriaRole.Listitem, new() { Name = name, Exact = true });
        await Assertions.Expect(section.GetByTestId("credential")).ToHaveCountAsync(4);
        await Assertions.Expect(Credential("Standard first aid with infant and child CPR").GetByTestId("credential-state")).ToContainTextAsync("None on file.");
        await Assertions.Expect(Credential("Vulnerable sector check").GetByTestId("credential-state")).ToContainTextAsync("s. 60(1)");
        await Assertions.Expect(Credential("College of Early Childhood Educators registration").GetByTestId("credential-state")).ToContainTextAsync("None on file.");

        // First aid: the expiry is needed; one that expires in 20 days is due soon.
        var form = section.GetByTestId("credential-form");
        await form.Locator("#credential-kind").SelectOptionAsync("FirstAid");
        await form.GetByLabel("Certified on").FillAsync(Text(today.AddYears(-3).AddDays(20)));
        await form.GetByRole(AriaRole.Button, new() { Name = "Record the credential" }).ClickAsync();
        await Assertions.Expect(form.GetByTestId("credential-problems")).ToHaveTextAsync("Enter the day the certificate expires, as printed on it.");
        var expires = today.AddDays(20);
        await form.GetByLabel("Expires on").FillAsync(Text(expires));
        await form.GetByLabel("Certificate number").FillAsync("FA-1001");
        await form.GetByRole(AriaRole.Button, new() { Name = "Record the credential" }).ClickAsync();
        await Assertions.Expect(section.GetByTestId("credential-status")).ToHaveTextAsync("Recorded for Grace Mensah: Standard first aid with infant and child CPR.");
        var firstAid = Credential("Standard first aid with infant and child CPR");
        await Assertions.Expect(firstAid.GetByTestId("credential-state")).ToHaveTextAsync($"Expires {Day(expires)}.");
        await Assertions.Expect(firstAid).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("credential-alert"));
        await Assertions.Expect(firstAid.GetByTestId("credential-latest")).ToContainTextAsync("FA-1001");

        // A vulnerable sector check: the form says when the next is due; it has no expiry to enter.
        var checkedOn = today.AddYears(-1);
        await form.Locator("#credential-kind").SelectOptionAsync("VulnerableSectorCheck");
        await Assertions.Expect(form.GetByLabel("Expires on")).ToHaveCountAsync(0);
        await form.GetByLabel("Date of the check").FillAsync(Text(checkedOn));
        await Assertions.Expect(form.GetByTestId("credential-next-due")).ToContainTextAsync($"A new check will be due by {Day(checkedOn.AddYears(5))}");
        await form.GetByRole(AriaRole.Button, new() { Name = "Record the credential" }).ClickAsync();
        await Assertions.Expect(Credential("Vulnerable sector check").GetByTestId("credential-state"))
            .ToHaveTextAsync($"Dated {Day(checkedOn)}; a new check is due by {Day(checkedOn.AddYears(5))}.");
        await Assertions.Expect(section.GetByTestId("credential-history")).ToContainTextAsync("Everything recorded (2)");

        await page.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(page.GetByText("Credential recorded: Grace Mensah").First).ToBeVisibleAsync();

        // An educator of the same centre can't open it.
        var educator = await SignedInAsync(educatorEmail);
        await educator.GotoAsync(WebUrl($"/app/staff/{graceId}"));
        await Assertions.Expect(educator.GetByTestId("not-allowed")).ToHaveTextAsync("Not allowed");
        await Assertions.Expect(educator.GetByText("FA-1001")).ToHaveCountAsync(0);
    }

    private static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Day(DateOnly day) => day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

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
