using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, tasks 2, 3 and 6, on the screens: an owner opens a Calgary centre beside their
/// Ontario one, and each follows its own province's age groups, ratios and time; a wrong province
/// is put right; the setup wizard asks a new organisation for its first centre's province; and a
/// family chooses the kind of care they want. The test site leaves out the setting for the
/// provinces, as staging does, so these also check that it offers Alberta and Ontario without it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ProvinceScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly string[] OntarioGroups =
        ["Infant", "Toddler", "Preschool", "Kindergarten", "Primary/junior school age", "Junior school age"];

    private static readonly string[] AlbertaGroups =
    [
        "Infants under 12 months", "Infants 12 to under 19 months", "19 months to under 3 years", "3 to under 4 years", "4 years and older",
        "Out-of-school care", "Preschool care, under 3 years", "Preschool care, 3 years and older",
    ];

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
    public async Task AnOntarioAndAnAlbertaCentre_SideBySide_EachFollowItsOwnRules()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Sidebyside");
        var page = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/organisation");

        // The form starts on the province the organisation is in already, and offers the other.
        var province = page.GetByLabel("Province", new() { Exact = true });
        await Assertions.Expect(province).ToHaveValueAsync("ON");
        await Assertions.Expect(province.Locator("option")).ToHaveTextAsync(["Alberta", "Ontario"]);
        await province.SelectOptionAsync("AB");
        await page.GetByLabel("Centre name").FillAsync("Calgary");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add centre" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("setup-status")).ToHaveTextAsync("Added Calgary.");
        await Assertions.Expect(page.GetByTestId("centre-province")).ToHaveTextAsync(["Alberta", "Ontario"]);

        // Its hours are in Alberta's time, the only zone there is to choose.
        await page.GetByRole(AriaRole.Button, new() { Name = "Change hours for Calgary" }).ClickAsync();
        await Assertions.Expect(page.GetByLabel("Time zone").Locator("option")).ToHaveTextAsync(["Alberta time"]);
        await page.GetByLabel("Opens").FillAsync("07:00");
        await page.GetByLabel("Closes").FillAsync("18:00");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save hours" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("centre-hours")).ToHaveTextAsync(["7:00 AM to 6:00 PM, Alberta time", "Not set"]);

        // Rooms: the age groups on offer follow the centre chosen.
        await OpenAsync(page, "/app/rooms");
        var centre = page.GetByLabel("Centre", new() { Exact = true });
        var ageGroup = page.GetByLabel("Age group");
        await centre.SelectOptionAsync(new SelectOptionValue { Label = organisation.CentreName });
        await Assertions.Expect(ageGroup.Locator("option")).ToHaveTextAsync(OntarioGroups);
        await Assertions.Expect(ageGroup).ToHaveValueAsync("Toddler");
        await centre.SelectOptionAsync(new SelectOptionValue { Label = "Calgary" });
        await Assertions.Expect(ageGroup.Locator("option")).ToHaveTextAsync(AlbertaGroups);
        await Assertions.Expect(ageGroup).ToHaveValueAsync("InfantUnder12Months");
        Assert.Equal(["Daycare", "Out-of-school care", "Preschool care"], await ageGroup.Locator("optgroup").EvaluateAllAsync<string[]>("groups => groups.map(g => g.label)"));

        // A Calgary room for two-year-olds: 1:6 and at most 12, and a warning over that.
        await page.GetByLabel("Room name").FillAsync("Bears");
        await ageGroup.SelectOptionAsync(new SelectOptionValue { Label = "19 months to under 3 years" });
        await page.GetByLabel("Licensed capacity").FillAsync("14");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add room" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("room-status")).ToHaveTextAsync(
            "Saved Bears, with a warning: The capacity of 14 is more than the maximum of 12 for a group aged 19 months to under 3 years.");
        var bears = page.GetByTestId("room").Filter(new() { HasText = "Bears" });
        await Assertions.Expect(bears.Locator("td")).ToHaveTextAsync(["Bears", "19 months to under 3 years", "1:6", "12", "1 of 3 staff", "14", "None", "None", "Change"]);

        // The form stays on Calgary. A preschool care room has no maximum group.
        await Assertions.Expect(ageGroup).ToHaveValueAsync("InfantUnder12Months");
        await page.GetByLabel("Room name").FillAsync("Foxes");
        await ageGroup.SelectOptionAsync(new SelectOptionValue { Label = "Preschool care, 3 years and older" });
        await page.GetByLabel("Licensed capacity").FillAsync("40");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add room" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("room-status")).ToHaveTextAsync("Saved Foxes.");
        await Assertions.Expect(page.GetByTestId("room").Filter(new() { HasText = "Foxes" }).Locator("td"))
            .ToHaveTextAsync(["Foxes", "Preschool care, 3 years and older", "1:12", "No maximum", "1 of 4 staff", "40", "None", "None", "Change"]);

        // Task 6: Alberta's rules are under its own centre alone.
        await Assertions.Expect(page.GetByTestId("room-rules")).ToHaveCountAsync(1);

        // An Ontario room beside them keeps Ontario's rule.
        await centre.SelectOptionAsync(new SelectOptionValue { Label = organisation.CentreName });
        await Assertions.Expect(ageGroup).ToHaveValueAsync("Toddler");
        await page.GetByLabel("Room name").FillAsync("Busy Bees");
        await page.GetByLabel("Licensed capacity").FillAsync("15");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add room" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("room-status")).ToHaveTextAsync("Saved Busy Bees.");
        await Assertions.Expect(page.GetByTestId("room").Filter(new() { HasText = "Busy Bees" }).Locator("td"))
            .ToHaveTextAsync(["Busy Bees", "Toddler", "1:5", "15", "1 of 3 staff", "15", "None", "None", "Change"]);

        // Changing a room offers its own province's groups, and starts on its own.
        await page.GetByRole(AriaRole.Button, new() { Name = "Change Bears" }).ClickAsync();
        await Assertions.Expect(ageGroup).ToHaveValueAsync("DayCare19MonthsTo2Years");
        await Assertions.Expect(ageGroup.Locator("option")).ToHaveTextAsync(AlbertaGroups);

        // Task 4: a daycare room may have a rest period, of up to four hours; an out-of-school room has none.
        await ageGroup.SelectOptionAsync("OutOfSchoolCare");
        await Assertions.Expect(page.GetByLabel("Rest period starts")).ToHaveCountAsync(0);
        await ageGroup.SelectOptionAsync("DayCare19MonthsTo2Years");
        await Assertions.Expect(page.GetByTestId("room-rest-hint")).ToHaveTextAsync(
            "During the rest period the room may run at its rest ratio, while the children are lying down. The classroom tablet goes back to the full ratio once a nap ends.");
        await page.GetByLabel("Rest period starts").FillAsync("12:30");
        await page.GetByLabel("Rest period lasts (minutes, up to 240)").FillAsync("150");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save changes" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("room").Filter(new() { HasText = "Bears" }).GetByTestId("room-rest-period")).ToHaveTextAsync("12:30 PM to 3:00 PM");

        // The same page in French.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.Users.SingleAsync(u => u.Email == organisation.OwnerEmail)).Language = "fr";
            await db.SaveChangesAsync();
        }
        var french = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(french, "/app/rooms");
        await Assertions.Expect(french.GetByTestId("room").Filter(new() { HasText = "Bears" })).ToContainTextAsync("19 mois à moins de 3 ans");
        await Assertions.Expect(french.GetByTestId("room").Filter(new() { HasText = "Foxes" })).ToContainTextAsync("Aucun maximum");
        await Assertions.Expect(french.GetByTestId("room-warning")).ToHaveTextAsync("La capacité de 14 dépasse le maximum de 12 pour un groupe de 19 mois à moins de 3 ans.");
    }

    [Fact]
    public async Task AWrongProvince_IsPutRight_AndStaysOnceTheCentreHasARoom()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Corrected");
        var page = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/organisation");

        await page.GetByRole(AriaRole.Button, new() { Name = $"Change the province of {organisation.CentreName}" }).ClickAsync();
        var form = page.GetByTestId("centre-province-form");
        await Assertions.Expect(form.GetByLabel("Province")).ToHaveValueAsync("ON");
        await form.GetByLabel("Province").SelectOptionAsync("AB");
        await form.GetByRole(AriaRole.Button, new() { Name = "Save province" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("setup-status")).ToHaveTextAsync("Saved the province.");
        await Assertions.Expect(page.GetByTestId("centre-province")).ToHaveTextAsync("Alberta");
        await Assertions.Expect(form).ToHaveCountAsync(0);

        await OpenAsync(page, "/app/rooms");
        await page.GetByLabel("Room name").FillAsync("Bears");
        await page.GetByLabel("Licensed capacity").FillAsync("6");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add room" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("room-status")).ToHaveTextAsync("Saved Bears.");

        await OpenAsync(page, "/app/organisation");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = $"Change hours for {organisation.CentreName}" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = $"Change the province of {organisation.CentreName}" })).ToHaveCountAsync(0);

        // The audit log says it in words.
        await OpenAsync(page, "/app/audit");
        await Assertions.Expect(page.Locator("main")).ToContainTextAsync("Province: Ontario → Alberta");
        await Assertions.Expect(page.Locator("main")).ToContainTextAsync("Age group: infants under 12 months");
    }

    [Fact]
    public async Task ANewOrganisation_ChoosesItsFirstCentresProvince_AndGetsItsAgeGroups()
    {
        // An owner whose organisation has no centre yet, as after signing up.
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Firstcalgary");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            await db.Centres.Where(c => c.Id == organisation.CentreId).ExecuteDeleteAsync();
        }
        var page = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/get-started");

        // The province comes first: no time zone is asked until it is chosen, and without it nothing is saved.
        await Assertions.Expect(page.GetByLabel("Province")).ToHaveValueAsync("");
        await Assertions.Expect(page.GetByLabel("Time zone")).ToHaveCountAsync(0);
        await page.GetByLabel("Centre name").FillAsync("Bow River");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save the centre" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("get-started-error")).ToHaveTextAsync("Choose the centre's province.");

        await page.GetByLabel("Province").SelectOptionAsync("ON");
        await Assertions.Expect(page.GetByLabel("Time zone")).ToHaveValueAsync("America/Toronto");
        await page.GetByLabel("Province").SelectOptionAsync("AB");
        await Assertions.Expect(page.GetByLabel("Time zone")).ToHaveValueAsync("America/Edmonton");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save the centre" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("get-started-centre")).ToHaveTextAsync("Bow River: 7:00 AM to 6:00 PM, Alberta time.");

        await Assertions.Expect(page.GetByLabel("Age group").Locator("option")).ToHaveTextAsync(AlbertaGroups);
        await page.GetByLabel("Room name").FillAsync("Bears");
        await page.GetByLabel("Age group").SelectOptionAsync("DayCare3Years");
        await page.GetByLabel("Licensed capacity").FillAsync("16");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add the room" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("get-started-room")).ToContainTextAsync("Bears: 3 to under 4 years, licensed for 16");
        // The next room starts on the same age group.
        await Assertions.Expect(page.GetByLabel("Age group")).ToHaveValueAsync("DayCare3Years");
    }

    private async Task OpenAsync(IPage page, string path)
    {
        await page.GotoAsync(WebUrl(path));
        await Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();
    }

    /// <summary>Alberta plan, task 6: a Calgary centre with daycare and out-of-school care, and the rules its rooms follow.</summary>
    [Fact]
    public async Task AFamilyChoosesDaycareOrOutOfSchoolCare_AndTheCentreSeesWhich()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Kindsofcare");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            await db.Centres.Where(c => c.Id == organisation.CentreId)
                .ExecuteUpdateAsync(c => c.SetProperty(x => x.Province, Provinces.Alberta).SetProperty(x => x.TimeZoneId, "America/Edmonton"));
            foreach (var (name, group) in new[] { ("Bears", AgeGroup.DayCare4YearsAndOlder), ("Homework club", AgeGroup.OutOfSchoolCare) })
            {
                db.Rooms.Add(new Room
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = name, AgeGroup = group,
                    LicensedCapacity = 20, CreatedAtUtc = DateTimeOffset.UtcNow,
                });
            }
            await db.SaveChangesAsync();
        }

        // The family, signed out, on a phone. The form asks for the kind of care and explains each.
        var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 390, Height = 844 } });
        var family = await context.NewPageAsync();
        await family.GotoAsync(WebUrl($"/inquire/{organisation.CentreId}"));
        var kinds = family.GetByRole(AriaRole.Radiogroup, new() { Name = "Kind of care" });
        await Assertions.Expect(kinds.GetByRole(AriaRole.Radio)).ToHaveCountAsync(2);
        await Assertions.Expect(kinds).ToContainTextAsync("Before and after school, at lunch and when schools are closed, for children in kindergarten or school.");

        var today = DateOnly.FromDateTime(DateTime.Today);
        await family.GetByLabel("First name").FillAsync("Noah");
        await family.GetByLabel("Last name").FillAsync("Park");
        await family.GetByLabel("Date of birth (or the expected date)").FillAsync(today.AddYears(-5).ToString("yyyy-MM-dd"));
        await family.GetByLabel("Start date").FillAsync(today.AddMonths(4).ToString("yyyy-MM-dd"));
        await family.GetByLabel("Monday").CheckAsync();
        await family.GetByLabel("Your name").FillAsync("June Park");
        await family.GetByLabel("Email").FillAsync($"june-{organisation.Id:N}@family.example");
        await family.GetByLabel(new System.Text.RegularExpressions.Regex("may keep these details")).CheckAsync();
        await family.GetByRole(AriaRole.Button, new() { Name = "Send the inquiry" }).ClickAsync();
        await Assertions.Expect(family.GetByTestId("inquiry-problems").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(["Choose the kind of care you'd like."]);
        // What was typed is still there; only the choice is missing.
        await Assertions.Expect(family.GetByLabel("First name")).ToHaveValueAsync("Noah");
        await kinds.GetByLabel("Out-of-school care").CheckAsync();
        await family.GetByRole(AriaRole.Button, new() { Name = "Send the inquiry" }).ClickAsync();
        await Assertions.Expect(family.GetByTestId("inquiry-sent")).ToBeVisibleAsync();

        // The same form in French.
        await family.GotoAsync(WebUrl($"/inquire/{organisation.CentreId}"));
        await family.GetByTestId("language-choice").ClickAsync();
        await Assertions.Expect(family.GetByRole(AriaRole.Radiogroup, new() { Name = "Type de garde" })).ToContainTextAsync("Garde parascolaire");
        await context.DisposeAsync();

        // The centre: Noah waits for out-of-school care, until his family changes their mind.
        var owner = await SignedInPageAsync(organisation.OwnerEmail);
        await OpenAsync(owner, "/app/enrollment");
        await Assertions.Expect(owner.GetByTestId("waitlist-group")).ToHaveTextAsync(["Out-of-school care (1 waiting)"]);
        var kind = owner.GetByTestId("inquiry").GetByLabel("Kind of care");
        await Assertions.Expect(kind).ToHaveValueAsync("OutOfSchoolCare");
        await Assertions.Expect(kind.Locator("option")).ToHaveTextAsync(["Daycare", "Out-of-school care"]);
        await kind.SelectOptionAsync("DayCare");
        await Assertions.Expect(owner.GetByTestId("waitlist-group")).ToHaveTextAsync(["Daycare: 4 years and older (1 waiting)"]);
        await OpenAsync(owner, "/app/audit");
        await Assertions.Expect(owner.Locator("main")).ToContainTextAsync("Kind of care on the waitlist set: Noah Park");
        await Assertions.Expect(owner.Locator("main")).ToContainTextAsync("Kind of care: Daycare");

        // Rooms: every number with its section, closed until it is asked for.
        await OpenAsync(owner, "/app/rooms");
        var rules = owner.GetByTestId("room-rules");
        await Assertions.Expect(rules.GetByRole(AriaRole.Table)).ToBeHiddenAsync();
        await rules.GetByText("Alberta's rules for each age group").ClickAsync();
        await Assertions.Expect(rules.GetByRole(AriaRole.Table)).ToBeVisibleAsync();
        await Assertions.Expect(rules.GetByTestId("room-rule")).ToHaveCountAsync(8);
        await Assertions.Expect(rules.GetByTestId("room-rule").Nth(2).Locator("td")).ToHaveTextAsync(
            ["19 months to under 3 years", "1:6", "1:12", "12", "1 of 3 staff, 8:30 AM to 4:30 PM", "ss. 27(1), 27(2), 30(a)"]);
        await Assertions.Expect(rules.GetByTestId("room-rule").Nth(5).Locator("td")).ToHaveTextAsync(
            ["Out-of-school care", "1:15", "The same", "30", "1 of 4 staff", "ss. 27.1, 30.1(a)"]);
        await Assertions.Expect(rules.GetByTestId("room-rules-source")).ToContainTextAsync("In force since February 1, 2021.");
        await Assertions.Expect(rules.GetByRole(AriaRole.Link)).ToHaveAttributeAsync("href", "https://kings-printer.alberta.ca/documents/Regs/2008_143.pdf");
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
