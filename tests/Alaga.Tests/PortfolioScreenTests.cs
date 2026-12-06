using System.Globalization;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.1, task 3, in a real browser with the demo data: the demo parent opens Maya's page on
/// their phone, follows "Maya's portfolio", and sees the observation the centre shared, with its
/// day and foundations, under its month; the one not shared isn't there. The test's observations
/// are taken out at the end, so Maya's portfolio stays as the demo data makes it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class PortfolioScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string ParentEmail = "parent@demo.alaga.test";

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
    public async Task TheParent_SeesTheSharedObservations_InMayasPortfolio()
    {
        var tag = Guid.NewGuid().ToString()[..6];
        var shared = $"Poured water between cups without spilling ({tag}).";
        var notShared = $"Not for the family yet ({tag}).";
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime).AddDays(-3);
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() };
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(DemoData.OrganisationId)))
        {
            foreach (var (id, text, isShared) in new[] { (ids[0], shared, true), (ids[1], notShared, false) })
            {
                var observation = new Observation
                {
                    Id = id, OrganisationId = DemoData.OrganisationId, CentreId = DemoData.CentreId, ObservedOn = day, Text = text,
                    Foundations = LearningFoundation.WellBeing | LearningFoundation.Engagement, SharedWithFamily = isShared,
                    RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Test educator",
                };
                observation.Children.Add(new ObservationChild { Id = Guid.NewGuid(), OrganisationId = DemoData.OrganisationId, ObservationId = id, ChildId = DemoData.Maya.Id });
                db.Observations.Add(observation);
            }
            await db.SaveChangesAsync();
        }
        try
        {
            var parent = await SignedInAsync(ParentEmail, playwright.Devices["iPhone 13"]);
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Maya.Id}"));
            await parent.GetByTestId("family-portfolio-link").ClickAsync();
            await parent.WaitForURLAsync(url => url.EndsWith($"/app/family/{DemoData.Maya.Id}/portfolio"));
            await Assertions.Expect(parent.GetByTestId("family-portfolio-heading")).ToHaveTextAsync("Maya's portfolio");

            var observation = parent.GetByTestId("family-observation").Filter(new() { HasText = tag });
            await Assertions.Expect(observation).ToHaveCountAsync(1);
            await Assertions.Expect(observation.GetByTestId("family-observation-text")).ToHaveTextAsync(shared);
            await Assertions.Expect(observation.GetByTestId("family-observation-day")).ToHaveTextAsync(day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture));
            await Assertions.Expect(observation.GetByTestId("family-observation-foundation")).ToHaveTextAsync(["Well-being", "Engagement"]);
            var month = parent.GetByTestId("family-portfolio-month").Filter(new() { HasText = tag });
            await Assertions.Expect(month.GetByRole(AriaRole.Heading)).ToHaveTextAsync(day.ToString("MMMM yyyy", CultureInfo.InvariantCulture));
            await Assertions.Expect(parent.GetByText(notShared)).ToHaveCountAsync(0);

            // Another child's portfolio isn't theirs to see.
            await parent.GotoAsync(WebUrl($"/app/family/{DemoData.Leo.Id}/portfolio"));
            await Assertions.Expect(parent.GetByTestId("family-portfolio-not-found")).ToBeVisibleAsync();
        }
        finally
        {
            await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(DemoData.OrganisationId));
            db.ObservationChildren.RemoveRange(await db.ObservationChildren.Where(l => ids.Contains(l.ObservationId)).ToListAsync());
            db.Observations.RemoveRange(await db.Observations.Where(o => ids.Contains(o.Id)).ToListAsync());
            await db.SaveChangesAsync();
        }
    }

    private async Task<IPage> SignedInAsync(string email, BrowserNewContextOptions device)
    {
        device.IgnoreHTTPSErrors = true;
        var context = await browser.NewContextAsync(device);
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
