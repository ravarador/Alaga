using System.Globalization;
using Alaga.Data;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Gaps in the plan, task 1, in a real browser, in an organisation of its own. From the Staff page the
/// director opens the training on policies: both staff have everything to do. They're told what a training
/// needs, record one for both on every policy, change a policy so that it's to do again, say why the centre
/// has no waiting list, add a policy of their own, and take a training back. Each shows on the person's own
/// page, in the record to download and in the audit log. An educator can't open it. In French at a phone's
/// width nothing runs off the page.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class StaffTrainingScreenTests(AspireAppFixture fixture) : IAsyncLifetime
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
    public async Task TheDirector_RecordsTraining_AndSeesWhoStillNeedsWhat()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Training");
        var graceId = Guid.NewGuid();
        await using (var services = await TestAccounts.ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            StaffMember Member(Guid id, string name, StaffKind kind) => new()
            {
                Id = id, OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = name, Kind = kind,
                StartDate = new DateOnly(2024, 1, 8), CreatedAtUtc = DateTimeOffset.UtcNow,
            };
            db.Staff.AddRange(Member(graceId, "Grace Mensah", StaffKind.Supervisor), Member(Guid.NewGuid(), "Liam Fraser", StaffKind.Employee), Member(Guid.NewGuid(), "Sam Rivera", StaffKind.StudentOrVolunteer));
            await db.SaveChangesAsync();
        }
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "training-director", Role.Director, organisation.Id, organisation.CentreId);
        var educatorEmail = await TestAccounts.CreateAccountAsync(fixture, "training-educator", Role.Educator, organisation.Id, organisation.CentreId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ontario).DateTime);

        var page = await SignedInAsync(directorEmail);
        await page.GotoAsync(WebUrl("/app/staff"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("staff-training")).ToHaveTextAsync("Training on policies: 2 of 2 staff members have training to do.");
        await page.GetByTestId("staff-training").GetByRole(AriaRole.Link, new() { Name = "Training on policies" }).ClickAsync();
        await page.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/app/staff/training");
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Training on policies");
        await Assertions.Expect(page.GetByTestId("training-asks")).ToContainTextAsync("O. Reg. 137/15, s. 58(1.1)");
        ILocator PersonText(string name) => page.GetByTestId("training-person").Filter(new() { HasText = name }).GetByTestId("training-person-text");
        await Assertions.Expect(PersonText("Grace Mensah")).ToHaveTextAsync("17 of 17 policies to do");
        await Assertions.Expect(PersonText("Sam Rivera")).ToHaveTextAsync("not needed for their kind of staff");

        // What a training needs.
        var form = page.GetByTestId("training-form");
        await form.GetByRole(AriaRole.Button, new() { Name = "Record the training" }).ClickAsync();
        await Assertions.Expect(form.GetByTestId("training-problems").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(["Tick who was trained.", "Tick the policies it was about."]);

        // A staff meeting about every policy, for the two employees.
        var meeting = today.AddDays(-10);
        await form.GetByLabel("Day of the training").FillAsync(Text(meeting));
        await form.GetByLabel("How it was done").FillAsync("Staff meeting: read and discussed");
        await form.GetByLabel("Grace Mensah").CheckAsync();
        await form.GetByLabel("Liam Fraser").CheckAsync();
        await form.GetByRole(AriaRole.Button, new() { Name = "Tick every policy" }).ClickAsync();
        await Assertions.Expect(form.GetByLabel("Waiting list")).ToBeCheckedAsync();
        await form.GetByRole(AriaRole.Button, new() { Name = "Record the training" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("training-status")).ToHaveTextAsync("Recorded for 2 people.");
        await Assertions.Expect(page.GetByTestId("training-summary")).ToHaveTextAsync("Everyone is trained on every policy.");
        await Assertions.Expect(form.GetByLabel("Grace Mensah")).Not.ToBeCheckedAsync();
        await Assertions.Expect(form.GetByTestId("training-problems")).ToHaveCountAsync(0);

        // The sleep policy changed since: to do again for both.
        var changed = today.AddDays(-3);
        var sleep = Policy(page, "Sleep supervision");
        await Assertions.Expect(sleep.GetByTestId("training-policy-text")).ToHaveTextAsync("2 of 2 trained.");
        await sleep.GetByRole(AriaRole.Button, new() { Name = "Change Sleep supervision" }).ClickAsync();
        await sleep.GetByLabel("Last changed on").FillAsync(Text(changed));
        await sleep.GetByRole(AriaRole.Textbox, new() { Name = "What changed" }).FillAsync("Checks every 10 minutes");
        await Assertions.Expect(sleep.GetByLabel("Staff need training on what changed")).ToBeCheckedAsync();
        await sleep.GetByLabel("Training is needed again").SelectOptionAsync("Every year");
        await sleep.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("training-status")).ToHaveTextAsync("Saved: Sleep supervision.");
        await Assertions.Expect(sleep.GetByTestId("training-policy-text")).ToHaveTextAsync($"0 of 2 trained. Last changed {Day(changed)}: Checks every 10 minutes. Training again: every year.");
        await Assertions.Expect(PersonText("Liam Fraser")).ToHaveTextAsync("1 of 17 policies to do");

        // The centre keeps no waiting list, and says why.
        var waiting = Policy(page, "Waiting list");
        await waiting.GetByRole(AriaRole.Button, new() { Name = "Change Waiting list" }).ClickAsync();
        await waiting.GetByLabel("This centre has this policy").UncheckAsync();
        await waiting.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Assertions.Expect(waiting.GetByTestId("training-policy-problems")).ToHaveTextAsync("Say why the centre has no such policy.");
        await waiting.GetByLabel("Why the centre has none").FillAsync("We keep no waiting list");
        await waiting.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Assertions.Expect(waiting.GetByTestId("training-policy-text")).ToHaveTextAsync("Not kept at this centre: We keep no waiting list");
        await Assertions.Expect(form.GetByLabel("Waiting list")).ToHaveCountAsync(0);

        // One of its own, trained on together with the changed one, at a second training.
        await page.GetByLabel("Another policy or procedure of your own").FillAsync("Snow days");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add it" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("training-status")).ToHaveTextAsync("Added: Snow days.");
        await form.GetByLabel("Grace Mensah").CheckAsync();
        await form.GetByLabel("Sleep supervision").CheckAsync();
        await form.GetByLabel("Snow days").CheckAsync();
        await form.GetByRole(AriaRole.Button, new() { Name = "Record the training" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("training-status")).ToHaveTextAsync("Recorded for 1 person.");
        await Assertions.Expect(PersonText("Grace Mensah")).ToHaveTextAsync("trained on every policy");
        await Assertions.Expect(PersonText("Liam Fraser")).ToHaveTextAsync("2 of 17 policies to do");
        await Assertions.Expect(page.GetByTestId("training-summary")).ToHaveTextAsync("1 of 2 staff members has training to do.");

        // The record downloads as a PDF.
        var answer = await page.APIRequest.GetAsync(WebUrl($"/app/staff/training/{organisation.CentreId}.pdf"));
        Assert.Equal((200, "application/pdf"), (answer.Status, answer.Headers["content-type"]));
        Assert.Equal("private, no-store", answer.Headers["cache-control"]);

        // Grace's own page says the same.
        await page.GetByTestId("training-person").GetByRole(AriaRole.Link, new() { Name = "Grace Mensah" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("staff-member-training-text")).ToHaveTextAsync("Grace Mensah: trained on every policy");
        await Assertions.Expect(page.GetByTestId("training-state").Filter(new() { HasText = "Sleep supervision" })).ToHaveTextAsync($"Sleep supervision: trained {Day(today)}; again by {Day(today.AddYears(1))}");
        await page.GetByTestId("staff-member-training").GetByRole(AriaRole.Link, new() { Name = "Record a training" }).ClickAsync();

        // The second training is taken back, after asking once.
        var second = page.GetByTestId("training").First;
        await Assertions.Expect(second).ToContainTextAsync("About: Sleep supervision, Snow days");
        await second.GetByRole(AriaRole.Button, new() { Name = $"Remove the training of {Day(today)}" }).ClickAsync();
        await second.GetByRole(AriaRole.Button, new() { Name = "Yes, remove" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("training-status")).ToHaveTextAsync($"The training of {Day(today)} is removed. It no longer counts.");
        await Assertions.Expect(second.GetByTestId("training-removed")).ToContainTextAsync("it no longer counts.");
        await Assertions.Expect(PersonText("Grace Mensah")).ToHaveTextAsync("2 of 17 policies to do");

        await page.GotoAsync(WebUrl("/app/audit"));
        await Assertions.Expect(page.GetByText($"Training on policies removed: {Day(today)}").First).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("Policy, for staff training: Snow days").First).ToBeVisibleAsync();

        // An educator of the same centre can open neither the page nor the record.
        var educator = await SignedInAsync(educatorEmail);
        await educator.GotoAsync(WebUrl("/app/staff/training"));
        await Assertions.Expect(educator.GetByTestId("not-allowed")).ToHaveTextAsync("Not allowed");
        Assert.DoesNotContain("application/pdf", (await educator.APIRequest.GetAsync(WebUrl($"/app/staff/training/{organisation.CentreId}.pdf"))).Headers["content-type"]);
    }

    [Fact]
    public async Task InFrenchOnAPhone_ThePageFits_WithEachPolicyAndTheFormOpen()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "TrainingFrench");
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, "training-french-director", Role.Director, organisation.Id, organisation.CentreId);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.Staff.Add(new StaffMember
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = "Grace Mensah", Kind = StaffKind.Supervisor,
                StartDate = new DateOnly(2024, 1, 8), CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            (await db.Users.SingleAsync(u => u.Email == directorEmail)).Language = "fr";
            await db.SaveChangesAsync();
        }

        var page = await SignedInAsync(directorEmail, new() { Width = 390, Height = 844 });
        await page.GotoAsync(WebUrl("/app/staff/training"));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToHaveTextAsync("Formation sur les politiques");
        await page.GetByText("Chaque politique", new() { Exact = true }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("training-state")).ToHaveCountAsync(17);
        var sleep = Policy(page, "Supervision du sommeil");
        await sleep.GetByRole(AriaRole.Button, new() { Name = "Modifier" }).ClickAsync();
        await Assertions.Expect(sleep.GetByTestId("training-policy-form")).ToBeVisibleAsync();
        Assert.Empty(await page.EvaluateAsync<string[]>(
            """
            () => document.documentElement.scrollWidth <= innerWidth ? [] : [...document.querySelectorAll('body *')]
                .filter(e => e.getBoundingClientRect().right > innerWidth).map(e => e.outerHTML.slice(0, 160))
            """));
    }

    private static ILocator Policy(IPage page, string name) =>
        page.GetByTestId("training-policy").Filter(new() { Has = page.GetByText(name, new() { Exact = true }) });

    private static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Day(DateOnly day) => day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    private async Task<IPage> SignedInAsync(string email, ViewportSize? size = null)
    {
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = size ?? new ViewportSize { Width = 1280, Height = 900 } });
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
