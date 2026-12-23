using System.Globalization;
using System.Text.RegularExpressions;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// Individualized plans for severe allergies and medical needs (gaps in the plan, task 6), in a real
/// browser: a director writes one, a parent agrees to it on their phone, and staff read it on the room's
/// tablet. What a family is told, who may do what, and the rules are database and unit tests.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class IndividualPlanScreenTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Toronto = CentreTime.Zone("America/Toronto");

    private static readonly IndividualPlanContent Peanuts = new(
        SevereAllergy: true, MedicalNeed: false, "Anaphylactic allergy to peanuts", "Hives, swelling lips, trouble breathing",
        "1. Give the EpiPen Jr in the thigh.\n2. Call 911.\n3. Call her mother.", "EpiPen Jr, in the red bag by the door", "Staff, in the red bag",
        "No nuts in the room", Away: "The red bag comes along");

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
    public async Task ADirectorWritesAPlan_AParentAgreesOnTheirPhone_AndStaffReadItOnTheTablet()
    {
        var place = await SavedPlaceAsync("PlanWritten");
        var today = await TodayAsync();
        var tablet = await UnlockedTabletAsync(place);
        await Assertions.Expect(tablet.GetByTestId("child-row")).ToHaveCountAsync(2);
        await Assertions.Expect(tablet.GetByTestId("plan-button")).ToHaveCountAsync(0);
        await Assertions.Expect(tablet.GetByTestId("plans-to-read")).ToHaveCountAsync(0);

        // The list of children says who needs one, and the child's page why.
        var office = await SignedInAsync(place.DirectorEmail);
        await office.GotoAsync(WebUrl("/app/children"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("plan-flag")).ToHaveTextAsync(["No plan for a severe alert"]);
        await office.GotoAsync(WebUrl($"/app/children/{place.Theo}"));
        await Assertions.Expect(office.GetByTestId("child-plan-none")).ToHaveTextAsync("No plan. One is for a severe allergy or a medical need.");
        await office.GotoAsync(WebUrl($"/app/children/{place.Iris}"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("child-plan-missing")).ToContainTextAsync("Iris Novak has a severe health alert and no plan yet. Ontario asks for a plan for each child with an anaphylactic allergy");
        await office.GetByTestId("child-plan-link").ClickAsync();
        await office.WaitForURLAsync(WebUrl($"/app/children/{place.Iris}/plan"));

        // The form starts with what the alert says. What is missing is said, and what was typed stays.
        await Assertions.Expect(office.GetByLabel("A severe allergy (anaphylaxis)")).ToBeCheckedAsync();
        await Assertions.Expect(office.Locator("#plan-condition")).ToHaveValueAsync("Allergy: Peanuts");
        await Assertions.Expect(office.Locator("#plan-steps")).ToHaveValueAsync("EpiPen in the red bag");
        await office.Locator("#plan-condition").FillAsync(Peanuts.Condition);
        await office.GetByRole(AriaRole.Button, new() { Name = "Save, and ask the family" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("plan-problem")).ToHaveTextAsync("Say which signs staff watch for.");
        await office.Locator("#plan-signs").FillAsync(Peanuts.Signs);
        await office.Locator("#plan-steps").FillAsync(Peanuts.Steps);
        await office.Locator("#plan-medication").FillAsync(Peanuts.Medication!);
        await office.Locator("#plan-expires").FillAsync(Iso(today.AddDays(90)));
        await office.GetByRole(AriaRole.Button, new() { Name = "Save, and ask the family" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("plan-problem")).ToHaveTextAsync("Say who may carry the medication, or that nobody does. Ontario asks for it in the plan.");
        await Assertions.Expect(office.Locator("#plan-condition")).ToHaveValueAsync(Peanuts.Condition);
        await office.Locator("#plan-carried").FillAsync(Peanuts.CarriedBy!);
        await office.GetByRole(AriaRole.Button, new() { Name = "Save, and ask the family" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("plan-status")).ToHaveTextAsync("Saved. The family is asked to read it, with 1 email.");
        await Assertions.Expect(office.GetByTestId("plan-says").Locator("dd")).ToHaveTextAsync(
            [Peanuts.Condition, Peanuts.Signs, Peanuts.Steps, $"{Peanuts.Medication}\nIt expires on {Full(today.AddDays(90))}.", Peanuts.CarriedBy!]);
        await Assertions.Expect(office.GetByTestId("plan-standing")).ToHaveTextAsync("No parent has agreed to it yet.");
        await Assertions.Expect(office.GetByTestId("plan-readers-count")).ToHaveTextAsync("2 people who work here haven't read it yet.");

        // The tablet has it by itself, and asks Grace, who unlocked it, to read it.
        await Assertions.Expect(tablet.GetByTestId("plans-to-read")).ToContainTextAsync("Grace Mensah hasn't read the plan for:");
        await Assertions.Expect(tablet.GetByTestId("plan-button")).ToHaveCountAsync(1);
        await tablet.SetViewportSizeAsync(1024, 400);
        await tablet.GetByTestId("plan-to-read").ClickAsync();
        var panel = tablet.GetByTestId("plan-panel");
        await Assertions.Expect(panel.Locator("h4")).ToHaveTextAsync("Plan for Iris Novak");
        await Assertions.Expect(panel.Locator("h4")).ToBeFocusedAsync();
        // On a screen this low the plan doesn't fit, so it starts at the top, and the bar of buttons, which else stays there, doesn't cover it.
        Assert.True(await panel.Locator("h4").EvaluateAsync<bool>(
            "title => { const at = title.getBoundingClientRect(); return at.top >= 0 && at.top < 100 && title.contains(document.elementFromPoint(at.left + 5, at.top + 2)); }"));
        await tablet.SetViewportSizeAsync(1280, 800);
        await Assertions.Expect(panel).ToContainTextAsync("Call 911.");
        await Assertions.Expect(panel.GetByTestId("plan-panel-person")).ToHaveTextAsync(new Regex(@"Petra Novak\s+Mother\s+416-555-0177"));
        await Assertions.Expect(panel.GetByTestId("plan-panel-standing")).ToHaveTextAsync("No parent has agreed to it yet.");
        await panel.GetByRole(AriaRole.Button, new() { Name = "I'm Grace Mensah, and I've read this plan" }).ClickAsync();
        await Assertions.Expect(tablet.GetByText("Saved: Grace Mensah has read the plan for Iris Novak.")).ToBeVisibleAsync();
        await Assertions.Expect(tablet.GetByTestId("plans-to-read")).ToHaveCountAsync(0);
        await Assertions.Expect(panel).ToHaveCountAsync(0);

        // The parent finds it first, reads all of it, and agrees.
        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(phone.GetByTestId("family-plan-to-read")).ToHaveTextAsync("A plan to read and agree to");
        await FitsAsync(phone);
        await phone.GotoAsync(WebUrl($"/app/family/{place.Iris}"));
        await Assertions.Expect(phone.GetByTestId("family-plan-awaited")).ToContainTextAsync("Please read it and agree");
        await FitsAsync(phone);
        await phone.GetByTestId("family-plan-awaited").GetByRole(AriaRole.Link).ClickAsync();
        await phone.WaitForURLAsync(WebUrl($"/app/family/{place.Iris}/plan"));
        await Assertions.Expect(phone.Locator("h1")).ToHaveTextAsync("Individualized plan for Iris");
        await Assertions.Expect(phone.GetByTestId("family-plan").Locator("dd")).ToHaveTextAsync(
            [Peanuts.Condition, Peanuts.Signs, Peanuts.Steps, $"{Peanuts.Medication}\nIt expires on {Full(today.AddDays(90))}.", Peanuts.CarriedBy!]);
        await Assertions.Expect(phone.GetByTestId("family-plan-form")).ToContainTextAsync("I went through this plan for Iris and agree to it. Staff may give the medication in it, as the plan says.");
        await FitsAsync(phone);
        await phone.GetByLabel("Type your full name to sign").FillAsync("Petra Novak");
        await phone.GetByRole(AriaRole.Button, new() { Name = "I agree" }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("plan-thanks")).ToHaveTextAsync("Thank you. The staff at PlanWritten Main see that you agreed.");
        await Assertions.Expect(phone.GetByTestId("family-plan-signed")).ToHaveTextAsync(
            $"Agreed: Petra Novak (Mother), in the app on {Full(today)}. The centre goes through it with you again by {Full(today.AddYears(1).AddDays(-1))}.");
        await Assertions.Expect(phone.GetByTestId("family-plan-form")).ToHaveCountAsync(0);
        await FitsAsync(phone);
        await phone.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(phone.GetByTestId("family-plan-to-read")).ToHaveCountAsync(0);

        // It stays one tap away on the tablet, now with her name.
        await tablet.GetByTestId("plan-button").ClickAsync();
        await Assertions.Expect(panel.GetByTestId("plan-panel-standing")).ToHaveTextAsync($"Agreed: Petra Novak (Mother), in the app on {Full(today)}.");
        await Assertions.Expect(panel.GetByTestId("plan-panel-read")).ToContainTextAsync("Grace Mensah has read this plan.");
        await tablet.GetByTestId("plan-button").ClickAsync();
        await Assertions.Expect(panel).ToHaveCountAsync(0);

        // Rosa cooks and has no tablet, so the director writes it down. Then nothing is missing.
        await office.GotoAsync(WebUrl($"/app/children/{place.Iris}/plan"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("plan-standing")).ToContainTextAsync($"Agreed: Petra Novak (Mother), in the app on {Full(today)}.");
        await Assertions.Expect(office.GetByTestId("plan-readers-count")).ToHaveTextAsync("1 person who works here hasn't read it yet.");
        await Assertions.Expect(office.GetByTestId("plan-reader").Filter(new() { HasText = "Grace Mensah" })).ToContainTextAsync($"read it on {Full(today)}");
        await office.GetByRole(AriaRole.Button, new() { Name = "Rosa Ortiz has read it" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("plan-status")).ToHaveTextAsync("Saved for Rosa Ortiz.");
        await Assertions.Expect(office.GetByTestId("plan-readers-count")).ToHaveTextAsync("Everyone who works here has read it.");
        await office.GotoAsync(WebUrl("/app/children"));
        await Assertions.Expect(office.GetByTestId("child-link")).ToHaveCountAsync(2);
        await Assertions.Expect(office.GetByTestId("plan-flag")).ToHaveCountAsync(0);

        // Another family's child is nobody they can read about, and the office's page isn't theirs.
        await phone.GotoAsync(WebUrl($"/app/family/{place.Theo}/plan"));
        await Assertions.Expect(phone.GetByTestId("plan-not-found")).ToHaveTextAsync("There's no child here that you can see.");
        await phone.GotoAsync(WebUrl($"/app/children/{place.Iris}/plan"));
        await Assertions.Expect(phone.GetByTestId("plan-not-found")).ToHaveTextAsync("There's no child here that you can see.");
    }

    [Fact]
    public async Task ADirector_SavesANewDate_ChangesThePlan_TypesInAFormSignedOnPaper_AndEndsIt()
    {
        var place = await SavedPlaceAsync("PlanChanged");
        var today = await TodayAsync();
        await SavedPlanAsync(place, expiresOn: today.AddDays(-1), agreedOn: today.AddMonths(-3), readByGrace: true);
        var office = await SignedInAsync(place.DirectorEmail);

        // What is missing about it stands on the Inspection page.
        await office.GotoAsync(WebUrl("/app/inspection"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("inspection-plan-gap")).ToHaveTextAsync(
            [$"Iris Novak (Busy Bees): Not read yet by Rosa Ortiz. The medication expired on {Full(today.AddDays(-1))}: ask the parent for a new one."]);
        await office.GetByTestId("inspection-plan-gap").GetByRole(AriaRole.Link).ClickAsync();
        await office.WaitForURLAsync(WebUrl($"/app/children/{place.Iris}/plan"));

        // The new EpiPen came: only its date changes, and nobody is asked again.
        await Assertions.Expect(office.GetByTestId("plan-expiring")).ToHaveTextAsync($"The medication expired on {Full(today.AddDays(-1))}: ask the parent for a new one.");
        await office.Locator("#plan-new-date").FillAsync(Iso(today.AddDays(300)));
        await office.GetByTestId("plan-new-date-save").ClickAsync();
        await Assertions.Expect(office.GetByTestId("plan-status")).ToHaveTextAsync("The date is saved.");
        await Assertions.Expect(office.GetByTestId("plan-expiring")).ToHaveCountAsync(0);
        await Assertions.Expect(office.GetByTestId("plan-standing")).ToContainTextAsync("Agreed: Petra Novak");
        Assert.Contains("Agreed: Petra Novak", await PaperAsync(office), StringComparison.Ordinal);

        // The steps change, so the parent and the staff start again. The plan before stays on file.
        await office.GetByTestId("plan-change").ClickAsync();
        await Assertions.Expect(office.Locator("#plan-steps")).ToHaveValueAsync(Peanuts.Steps);
        await Assertions.Expect(office.Locator("#plan-expires")).ToHaveValueAsync(Iso(today.AddDays(300)));
        await office.Locator("#plan-steps").FillAsync("1. Give the EpiPen.\n2. Call 911.");
        await office.GetByRole(AriaRole.Button, new() { Name = "Save the change" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("plan-status")).ToHaveTextAsync("Saved. The family is asked to read it, with 1 email.");
        await Assertions.Expect(office.GetByTestId("plan-says")).ToContainTextAsync("1. Give the EpiPen.");
        await Assertions.Expect(office.GetByTestId("plan-standing")).ToHaveTextAsync("No parent has agreed to it yet.");
        await Assertions.Expect(office.GetByTestId("plan-readers-count")).ToHaveTextAsync("2 people who work here haven't read it yet.");
        var before = office.GetByTestId("plan-before");
        await Assertions.Expect(before.Locator("summary")).ToContainTextAsync("then changed by Test PlanChanged-director");
        await before.Locator("summary").ClickAsync();
        await Assertions.Expect(before).ToContainTextAsync("1. Give the EpiPen Jr in the thigh.");
        await Assertions.Expect(before).ToContainTextAsync("Petra Novak");
        await Assertions.Expect(before).ToContainTextAsync("Grace Mensah, ");

        // The family is reminded once a day at most. Her mother signs on paper at the door.
        await office.GetByTestId("plan-remind").ClickAsync();
        await Assertions.Expect(office.GetByTestId("plan-status")).ToHaveTextAsync("The family is reminded, with 1 email.");
        await Assertions.Expect(office.GetByTestId("plan-reminded")).ToContainTextAsync($"Last reminded on {Full(today)} at ");
        await office.GetByTestId("plan-remind").ClickAsync();
        await Assertions.Expect(office.GetByTestId("plan-warning")).ToHaveTextAsync("The family was already reminded today.");
        Assert.Contains("Name of the parent or guardian", await PaperAsync(office), StringComparison.Ordinal);
        await office.GetByTestId("plan-paper").Locator("summary").ClickAsync();
        await office.GetByRole(AriaRole.Button, new() { Name = "Save that it was signed" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("plan-paper-problem")).ToHaveTextAsync("Type the name of the parent who signed it.");
        await office.Locator("#paper-name").FillAsync("Petra Novak");
        await office.Locator("#paper-day").FillAsync(Iso(today));
        await office.GetByRole(AriaRole.Button, new() { Name = "Save that it was signed" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("plan-standing")).ToContainTextAsync($"Agreed: Petra Novak, on paper on {Full(today)} (typed in by Test PlanChanged-director).");
        await Assertions.Expect(office.GetByTestId("plan-remind")).ToHaveCountAsync(0);

        // It ends, and the page offers to write one again, as the alert is still there.
        await office.GetByTestId("plan-end").ClickAsync();
        await office.GetByRole(AriaRole.Button, new() { Name = "Keep" }).ClickAsync();
        await office.GetByTestId("plan-end").ClickAsync();
        await office.GetByTestId("plan-end-confirm").ClickAsync();
        await Assertions.Expect(office.GetByTestId("plan-status")).ToHaveTextAsync("The plan has ended. The family is told, with 1 email.");
        await Assertions.Expect(office.GetByTestId("plan-before")).ToHaveCountAsync(2);
        await Assertions.Expect(office.GetByTestId("plan-before").First.Locator("summary")).ToContainTextAsync("then ended by Test PlanChanged-director");
        await Assertions.Expect(office.GetByTestId("plan-write")).ToBeVisibleAsync();
        await office.GotoAsync(WebUrl("/app/inspection"));
        await Assertions.Expect(office.GetByTestId("inspection-plan-gap")).ToHaveTextAsync(["Iris Novak (Busy Bees): No plan, with a severe alert: Peanuts."]);
    }

    [Fact]
    public async Task WhenAPlanChanges_AParentsPageOpenedBefore_SaysSo_AndAsksAgain()
    {
        var place = await SavedPlaceAsync("PlanMeanwhile");
        await SavedPlanAsync(place);
        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl($"/app/family/{place.Iris}/plan"));
        await phone.GetByLabel("Type your full name to sign").FillAsync("Petra Novak");

        // Other steps, which isn't what the parent is about to sign.
        var office = await SignedInAsync(place.DirectorEmail);
        await office.GotoAsync(WebUrl($"/app/children/{place.Iris}/plan"));
        await IsReadyAsync(office);
        await office.GetByTestId("plan-change").ClickAsync();
        await office.Locator("#plan-steps").FillAsync("Call 911 first.");
        await office.GetByRole(AriaRole.Button, new() { Name = "Save the change" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("plan-status")).ToHaveTextAsync("Saved. The family is asked to read it, with 1 email.");

        await phone.GetByRole(AriaRole.Button, new() { Name = "I agree" }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("plan-problem")).ToHaveTextAsync("The centre changed or ended this plan. Here is what holds now.");
        await Assertions.Expect(phone.GetByTestId("family-plan")).ToContainTextAsync("Call 911 first.");
        await FitsAsync(phone);
        await Assertions.Expect(office.GetByTestId("plan-standing")).ToHaveTextAsync("No parent has agreed to it yet.");

        // Ended while the parent's page is open.
        await office.GetByTestId("plan-end").ClickAsync();
        await office.GetByTestId("plan-end-confirm").ClickAsync();
        await Assertions.Expect(office.GetByTestId("plan-status")).ToHaveTextAsync("The plan has ended. The family is told, with 1 email.");
        await phone.GetByLabel("Type your full name to sign").FillAsync("Petra Novak");
        await phone.GetByRole(AriaRole.Button, new() { Name = "I agree" }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("plan-problem")).ToHaveTextAsync("The centre changed or ended this plan. Here is what holds now.");
        await Assertions.Expect(phone.GetByTestId("no-plan")).ToHaveTextAsync("Iris has no plan now.");
    }

    [Fact]
    public async Task InFrench_TheParentAndTheDirector_ReadAndActInFrench()
    {
        var place = await SavedPlaceAsync("PlanFrench");
        var today = await TodayAsync();
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            await db.Users.Where(u => u.Email == place.ParentEmail || u.Email == place.DirectorEmail).ExecuteUpdateAsync(users => users.SetProperty(u => u.Language, "fr"));
        }
        await SavedPlanAsync(place);

        var phone = await SignedInAsync(place.ParentEmail, Phone());
        await phone.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(phone.GetByTestId("family-plan-to-read")).ToHaveTextAsync("Un plan à lire et à accepter");
        await phone.GetByTestId("family-plan-to-read").ClickAsync();
        await Assertions.Expect(phone.Locator("h1")).ToHaveTextAsync("Plan individualisé pour Iris");
        await Assertions.Expect(phone.GetByTestId("family-plan").Locator("dt")).ToHaveTextAsync(
            ["Allergie ou besoin médical", "Signes à surveiller", "Ce que fait le personnel", "Médicament", "Personnes qui peuvent l'avoir sur elles", "Prévention", "En cas d'évacuation ou de sortie"]);
        await FitsAsync(phone);
        await phone.GetByLabel("Entrez votre nom complet pour signer").FillAsync("Petra Novak");
        await phone.GetByRole(AriaRole.Button, new() { Name = "Je donne mon accord" }).ClickAsync();
        await Assertions.Expect(phone.GetByTestId("plan-thanks")).ToHaveTextAsync("Merci. Le personnel voit que vous avez donné votre accord (PlanFrench Main).");
        await FitsAsync(phone);

        var office = await SignedInAsync(place.DirectorEmail, Phone());
        await office.GotoAsync(WebUrl($"/app/children/{place.Iris}/plan"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.Locator("h1")).ToHaveTextAsync("Plan individualisé : Iris Novak");
        await Assertions.Expect(office.GetByTestId("plan-standing")).ToContainTextAsync("Accord donné : Petra Novak (Mother), dans l'application le ");
        await Assertions.Expect(office.GetByTestId("plan-readers-count")).ToHaveTextAsync("2 personnes qui travaillent ici ne l'ont pas encore lu.");
        await FitsAsync(office);
        await office.GetByRole(AriaRole.Button, new() { Name = "Rosa Ortiz l'a lu" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("plan-readers-count")).ToHaveTextAsync("1 personne qui travaille ici ne l'a pas encore lu.");
        await office.GetByTestId("plan-change").ClickAsync();
        await office.Locator("#plan-signs").FillAsync("");
        await office.GetByRole(AriaRole.Button, new() { Name = "Enregistrer la modification" }).ClickAsync();
        await Assertions.Expect(office.GetByTestId("plan-problem")).ToHaveTextAsync("Indiquez les signes que le personnel surveille.");
        await FitsAsync(office);
        await office.GotoAsync(WebUrl("/app/inspection"));
        await IsReadyAsync(office);
        await Assertions.Expect(office.GetByTestId("inspection-plan-gap")).ToContainTextAsync("Pas encore lu par Grace Mensah.");
        await FitsAsync(office);
    }

    private sealed record Place(TestOrganisation Organisation, Guid Room, Guid Iris, Guid Theo, Guid Grace, string ParentEmail, string DirectorEmail);

    /// <summary>
    /// A centre with one toddler room, an educator and a cook. Iris has a severe allergy, and her mother signs in
    /// and gets emails. Theo has no alert, and his family isn't on file.
    /// </summary>
    private async Task<Place> SavedPlaceAsync(string name)
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, name);
        var parentEmail = await TestAccounts.CreateAccountAsync(fixture, $"{name}-parent", Role.Parent, organisation.Id, organisation.CentreId);
        var directorEmail = await TestAccounts.CreateAccountAsync(fixture, $"{name}-director", Role.Director, organisation.Id, organisation.CentreId);
        var made = DateTimeOffset.UtcNow;
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Name = "Busy Bees",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = made,
        };
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = DateOnly.FromDateTime(DateTime.Today.AddMonths(-28)), CreatedAtUtc = made,
        };
        StaffMember Staff(string fullName, StaffKind kind) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, FullName = fullName, Kind = kind, CreatedAtUtc = made,
        };
        var (iris, theo) = (Child("Iris", "Novak"), Child("Theo", "Brandt"));
        var grace = Staff("Grace Mensah", StaffKind.Employee);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var petra = new Contact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Petra Novak", Email = parentEmail, Phone = "416-555-0177", CreatedAtUtc = made,
            UserId = (await db.Users.SingleAsync(u => u.Email == parentEmail)).Id,
        };
        db.AddRange(room, iris, theo, petra, grace, Staff("Rosa Ortiz", StaffKind.Other));
        db.Add(new HealthAlert
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = iris.Id, Kind = HealthAlertKind.Allergy, Name = "Peanuts", IsSevere = true,
            Instructions = "EpiPen in the red bag", CreatedAtUtc = made,
        });
        db.Add(new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = iris.Id, ContactId = petra.Id, Relationship = "Mother",
            IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = made,
        });
        await db.SaveChangesAsync();
        return new Place(organisation, room.Id, iris.Id, theo.Id, grace.Id, parentEmail, directorEmail);
    }

    /// <summary>Iris's plan, written four months ago, as it may have been agreed to and read since.</summary>
    private async Task SavedPlanAsync(Place place, DateOnly? expiresOn = null, DateOnly? agreedOn = null, bool readByGrace = false)
    {
        var written = DateTimeOffset.UtcNow.AddMonths(-4);
        var plan = IndividualPlan.From(Peanuts, Guid.NewGuid(), place.Organisation.Id, place.Iris, expiresOn, written, "Dana Director");
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Add(plan);
        if (agreedOn is { } day)
        {
            db.Add(new IndividualPlanAgreement
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, PlanId = plan.Id, SignedByName = "Petra Novak", SignedByRelationship = "Mother",
                SignedOn = day, RecordedAtUtc = written.AddMonths(1), RecordedByName = "Dana Director",
            });
        }
        if (readByGrace)
        {
            db.Add(new IndividualPlanReading { Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, PlanId = plan.Id, StaffMemberId = place.Grace, ReadAtUtc = written.AddDays(1) });
        }
        await db.SaveChangesAsync();
    }

    /// <summary>The words of the plan as the page's link gives it on paper.</summary>
    private static async Task<string> PaperAsync(IPage page)
    {
        var download = await page.RunAndWaitForDownloadAsync(() => page.GetByTestId("plan-pdf").ClickAsync());
        Assert.StartsWith("individualized-plan-", download.SuggestedFilename, StringComparison.Ordinal);
        using var document = PdfDocument.Open(await File.ReadAllBytesAsync((await download.PathAsync())!));
        var text = string.Join(" ", document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
        Assert.Contains("Iris Novak", text, StringComparison.Ordinal);
        return text;
    }

    /// <summary>Today in Toronto. In the last three minutes of the day the test waits for the next one, so it doesn't end on another day.</summary>
    private static async Task<DateOnly> TodayAsync()
    {
        var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Toronto).DateTime;
        var left = TimeSpan.FromDays(1) - now.TimeOfDay;
        if (left < TimeSpan.FromMinutes(3))
        {
            await Task.Delay(left + TimeSpan.FromSeconds(1));
            now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Toronto).DateTime;
        }
        return DateOnly.FromDateTime(now);
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Full(DateOnly day) => day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    private static Task IsReadyAsync(IPage page) => Assertions.Expect(page.Locator("main[data-render-mode=interactive]")).ToBeVisibleAsync();

    private static async Task FitsAsync(IPage page) =>
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"), "The page is wider than the screen.");

    private static BrowserNewContextOptions Phone() => new() { ViewportSize = new() { Width = 390, Height = 844 } };

    private async Task<IPage> SignedInAsync(string email, BrowserNewContextOptions? device = null)
    {
        device ??= new();
        device.IgnoreHTTPSErrors = true;
        var page = await (await browser.NewContextAsync(device)).NewPageAsync();
        await page.GotoAsync(WebUrl("/signin"));
        await page.GetByLabel("Email").FillAsync(email);
        await page.GetByLabel("Password").FillAsync(DemoData.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app"));
        return page;
    }

    /// <summary>The room's tablet, unlocked by Grace, on its one room.</summary>
    private async Task<IPage> UnlockedTabletAsync(Place place)
    {
        var page = await SignedInAsync(place.DirectorEmail);
        await page.GotoAsync(WebUrl("/app/tablets"));
        await page.GetByLabel("Staff member").SelectOptionAsync(new SelectOptionValue { Label = $"Grace Mensah ({place.Organisation.CentreName})" });
        await page.GetByLabel("New PIN").FillAsync("2468");
        await page.GetByLabel("The same PIN again").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Set PIN" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("tablets-status")).ToHaveTextAsync("PIN set.");
        await page.GetByLabel("Tablet name").FillAsync("Busy Bees tablet");
        await page.GetByRole(AriaRole.Button, new() { Name = "Use this device as a tablet" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet?registered=true"));

        await page.GetByLabel("Grace Mensah").CheckAsync();
        await page.GetByLabel("Your PIN").FillAsync("2468");
        await page.GetByRole(AriaRole.Button, new() { Name = "Unlock" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/tablet/home"));
        await IsReadyAsync(page);
        await page.GetByTestId("room-tab").Filter(new() { HasText = "Busy Bees" }).ClickAsync();
        return page;
    }

    private string WebUrl(string path) => new Uri(fixture.App.GetEndpoint("web", "https"), path).ToString();
}
