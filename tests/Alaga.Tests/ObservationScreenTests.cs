using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.1, task 1, in a real browser, in an organisation of its own: on Ava's page the owner
/// is told what an observation needs, then logs one of Ava and Ben with yesterday's photo of them,
/// tagged to engagement and shared with the families; stops sharing it; and finds it on Ben's page
/// and in the audit log.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ObservationScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheOwner_LogsAnObservationOfTwoChildren_WithTheirPhoto()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Observe");
        var (avaId, benId) = (Guid.NewGuid(), Guid.NewGuid());
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            var now = DateTimeOffset.UtcNow;
            var room = new Room
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees", AgeGroup = AgeGroup.Toddler,
                LicensedCapacity = 15, CreatedAtUtc = now,
            };
            Child NewChild(Guid id, string first) => new()
            {
                Id = id, OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id, FirstName = first, LastName = "Lind",
                DateOfBirth = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(-24), CreatedAtUtc = now,
            };
            var photo = new Photo { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id, Caption = "Sandbox", TakenAtUtc = now.AddDays(-1), ReceivedAtUtc = now };
            photo.Tags.Add(new PhotoTag { Id = Guid.NewGuid(), OrganisationId = organisation.Id, PhotoId = photo.Id, ChildId = avaId });
            db.AddRange(room, NewChild(avaId, "Ava"), NewChild(benId, "Ben"), photo);
            await db.SaveChangesAsync();
        }

        var page = await SignedInAsync(organisation.OwnerEmail);
        await OpenAsync(page, $"/app/children/{avaId}");
        var section = page.GetByTestId("child-observations");
        await Assertions.Expect(section.GetByTestId("no-observations")).ToHaveTextAsync("No observations of Ava Lind yet.");

        var form = section.GetByTestId("observation-form");
        await form.GetByRole(AriaRole.Button, new() { Name = "Log the observation" }).ClickAsync();
        await Assertions.Expect(form.GetByTestId("observation-problems")).ToHaveTextAsync("Write what you saw.Choose at least one foundation it shows.");

        await form.Locator("#observation-text").FillAsync("Took turns with the shovel and filled the bucket together.");
        await form.GetByLabel("Engagement").CheckAsync();
        await form.GetByLabel("Ben Lind").CheckAsync();
        await form.GetByTestId("observation-photo-choice").CheckAsync();
        await form.Locator("#observation-shared").CheckAsync();
        await form.GetByRole(AriaRole.Button, new() { Name = "Log the observation" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-status")).ToHaveTextAsync("Logged the observation.");

        var observation = section.GetByTestId("observation");
        await Assertions.Expect(observation).ToHaveCountAsync(1);
        await Assertions.Expect(observation.GetByTestId("observation-foundation")).ToHaveTextAsync("Engagement");
        await Assertions.Expect(observation.GetByTestId("observation-text")).ToHaveTextAsync("Took turns with the shovel and filled the bucket together.");
        await Assertions.Expect(observation).ToContainTextAsync("With Ben Lind");
        await Assertions.Expect(observation.GetByTestId("observation-photo")).ToHaveCountAsync(1);
        await Assertions.Expect(observation.GetByTestId("observation-shared")).ToHaveTextAsync("Shared with the family.");
        // Task 3: the portfolio, month by month, with how many show each foundation.
        await Assertions.Expect(section.GetByTestId("portfolio-month")).ToHaveTextAsync(
            TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture));
        await Assertions.Expect(section.GetByTestId("portfolio-summary")).ToHaveTextAsync(
            "1 observation: Belonging 0, Well-being 0, Engagement 1, Expression 0. 1 shared with the family.");

        await observation.GetByRole(AriaRole.Button, new() { Name = "Stop sharing" }).ClickAsync();
        await Assertions.Expect(observation.GetByTestId("observation-shared")).ToHaveTextAsync("Not shared with the family.");
        await Assertions.Expect(section.GetByTestId("portfolio-summary")).ToContainTextAsync("0 shared with the family.");

        await OpenAsync(page, $"/app/children/{benId}");
        await Assertions.Expect(page.GetByTestId("child-observations").GetByTestId("observation")).ToContainTextAsync("With Ava Lind");

        await page.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(page.GetByText("Observation logged").First).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Observation no longer shared with the family").First).ToBeVisibleAsync();
    }

    private async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(WebUrl(path));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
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
