using System.Security.Claims;
using System.Text;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Documents;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Inspection;
using Alaga.Web.Observations;
using Alaga.Web.Photos;
using Alaga.Web.Planner;
using Alaga.Web.Safety;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 5, against SQL Server: the records of a Calgary centre follow Alberta's rules,
/// beside a Toronto centre of the same organisation that keeps Ontario's. Observations and plans are
/// tagged with Flight's goals or nothing; a missing immunization record is no gap; fire drills follow
/// the fire code; there is no program statement, serious occurrence or hazard register; and the
/// inspection page looks only for what the province asks, with the incidents to report (task 9).
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AlbertaRecordsDatabaseTests(AspireAppFixture fixture)
{
    // Monday, December 14, 2026, 11:00 AM in Calgary (UTC-6 all year since 2026) and noon in Toronto.
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 17, 0, 0, TimeSpan.Zero);

    private static readonly DateOnly Today = new(2026, 12, 14);

    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4 handbook");

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>A centre with one room and one child, whose mother has an account.</summary>
    private sealed record CentrePlace(Centre Centre, Room Room, Child Child);

    private sealed record Place(Organisation Organisation, CentrePlace Calgary, CentrePlace Toronto, AlagaUser Mother);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var mother = new AlagaUser
        {
            Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@records.test", Email = $"{Guid.NewGuid():N}@records.test", DisplayName = "Ana Santos", CreatedAtUtc = now,
        };
        var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = mother.DisplayName, UserId = mother.Id, CreatedAtUtc = now };
        CentrePlace At(string city, string province, string zone, AgeGroup ageGroup, string child)
        {
            var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} {city}", Province = province, TimeZoneId = zone, CreatedAtUtc = now };
            var room = new Room { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = $"{city} room", AgeGroup = ageGroup, LicensedCapacity = 16, CreatedAtUtc = now };
            return new CentrePlace(centre, room, new Child
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id, FirstName = child, LastName = "Santos",
                DateOfBirth = new DateOnly(2023, 3, 14), StartDate = new DateOnly(2026, 9, 1), CreatedAtUtc = now,
            });
        }
        var place = new Place(
            organisation, At("Calgary", Provinces.Alberta, "America/Edmonton", AgeGroup.DayCare3Years, "Maya"),
            At("Toronto", Provinces.Ontario, "America/Toronto", AgeGroup.Preschool, "Leo"), mother);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Users.Add(mother);
        db.AddRange(organisation, contact);
        foreach (var at in new[] { place.Calgary, place.Toronto })
        {
            db.AddRange(at.Centre, at.Room, at.Child, new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = at.Child.Id, ContactId = contact.Id, Relationship = "Mother",
                IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now,
            });
        }
        await db.SaveChangesAsync();
        return place;
    }

    private static ClaimsPrincipal Owner(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Owner, centreId: null, "Olive Owner");

    private static ClaimsPrincipal Mother(Place place)
    {
        var person = SignedInDatabase.Person(place.Organisation.Id, Role.Parent, centreId: null, place.Mother.DisplayName);
        var identity = (ClaimsIdentity)person.Identity!;
        identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, place.Mother.Id.ToString()));
        return person;
    }

    private ChildrenService Children(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new FixedTime(Now), Links, new FileSystemPhotoStore(Path.GetTempPath()));

    private FamilyService Family(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, Children(user), Links, new FixedTime(Now));

    private ObservationService Observations(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new FixedTime(Now), Links, Family(user));

    private DocumentService Documents(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new FixedTime(Now), Family(user));

    [Fact]
    public async Task AChildOfThirteen_CanBeAddedInAlberta_ForASpecialNeed_AndNotInOntario()
    {
        var place = await SavedPlaceAsync("Alberta ages");
        var children = Children(Owner(place));
        ChildInput Born(CentrePlace at, DateOnly day) => new(at.Centre.Id, null, "Ira", "Santos", null, day, null);

        var ira = await children.AddChildAsync(Born(place.Calgary, Today.AddYears(-14).AddDays(1)));

        Assert.Equal("13 years 11 months", (await children.LoadChildAsync(ira))!.AgeText);
        Assert.Equal("Child care is for children under 13, or under 14 with a special need. Check the date of birth.",
            (await Assert.ThrowsAsync<ChildrenRefusedException>(() => children.AddChildAsync(Born(place.Calgary, Today.AddYears(-14))))).Message);
        Assert.Equal("Child care is for children under 13. Check the date of birth.",
            (await Assert.ThrowsAsync<ChildrenRefusedException>(() => children.AddChildAsync(Born(place.Toronto, Today.AddYears(-13))))).Message);
    }

    [Fact]
    public async Task ObservationsAndPlans_AreTaggedWithFlightsGoals_OrWithNone()
    {
        var place = await SavedPlaceAsync("Alberta observations");
        var observations = Observations(Owner(place));
        const LearningFoundation Goals = LearningFoundation.WellBeing | LearningFoundation.PlayAndPlayfulness;
        ObservationInput Saw(CentrePlace at, string text, LearningFoundation foundations, bool shared = false) => new([at.Child.Id], Today, text, foundations, null, shared);

        // Each centre has its own framework's, and only Alberta's may leave them all out.
        Assert.Equal(["Choose goals from the list."], await observations.AddAsync(Saw(place.Calgary, "Built a ramp.", LearningFoundation.Belonging)));
        Assert.Equal(["Choose at least one foundation it shows."], await observations.AddAsync(Saw(place.Toronto, "Built a ramp.", LearningFoundation.PlayAndPlayfulness)));
        Assert.Equal(["Choose at least one foundation it shows."], await observations.AddAsync(Saw(place.Toronto, "Built a ramp.", LearningFoundation.None)));
        Assert.Empty(await observations.AddAsync(Saw(place.Calgary, "Built a ramp and laughed as it fell.", Goals, shared: true)));
        Assert.Empty(await observations.AddAsync(Saw(place.Calgary, "Slept well.", LearningFoundation.None, shared: true)));
        Assert.Empty(await observations.AddAsync(Saw(place.Toronto, "Built a ramp.", LearningFoundation.Belonging)));

        var maya = (await observations.ForChildAsync(place.Calgary.Child.Id))!;
        Assert.Equal((Provinces.Alberta, Today), (maya.Province, maya.Today));
        Assert.Equal([LearningFoundation.None, Goals], maya.Observations.Select(o => o.Foundations).Order());
        Assert.Equal(Provinces.Ontario, (await observations.ForChildAsync(place.Toronto.Child.Id))!.Province);

        // Her mother reads the goals; the month's report counts each of Flight's four.
        var portfolio = (await Observations(Mother(place)).ForFamilyAsync(place.Calgary.Child.Id))!;
        Assert.Equal(Provinces.Alberta, portfolio.Province);
        Assert.Equal(["Well-being", "Play and playfulness"], portfolio.Observations.Single(o => o.Text.StartsWith("Built", StringComparison.Ordinal)).Foundations);
        Assert.Empty(portfolio.Observations.Single(o => o.Text.StartsWith("Slept", StringComparison.Ordinal)).Foundations);
        var evidence = (await observations.EvidenceAsync(place.Calgary.Room.Id, Today))!;
        Assert.Equal((Provinces.Alberta, 2), (evidence.Province, evidence.Total));
        Assert.Equal(
            ["Well-being 1", "Play and playfulness 1", "Communication and literacies 0", "Diversity and social responsibility 0"],
            evidence.Foundations.Select(f => $"{f.Name} {f.Observations}"));

        // Planned activities are held to the same lists.
        var planner = new PlannerService(new SignedInDatabase(fixture, Owner(place)), new CurrentUser { User = Owner(place) }, new FixedTime(Now));
        PlannedActivityInput Plan(LearningFoundation foundations) => new(Today.AddDays(1), "Snow painting", null, foundations);
        Assert.Equal(["Choose goals from the list."], await planner.AddAsync(place.Calgary.Room.Id, Plan(LearningFoundation.Engagement)));
        Assert.Equal(["Choose foundations from the list."], await planner.AddAsync(place.Toronto.Room.Id, Plan(LearningFoundation.CommunicationAndLiteracies)));
        Assert.Empty(await planner.AddAsync(place.Calgary.Room.Id, Plan(LearningFoundation.CommunicationAndLiteracies)));
        var week = (await planner.WeekAsync(place.Calgary.Room.Id, Today))!;
        Assert.Equal(Provinces.Alberta, week.Province);
        Assert.Equal(LearningFoundation.CommunicationAndLiteracies, Assert.Single(week.Days.SelectMany(d => d.Activities)).Foundations);

        // The log speaks of goals; the database takes nothing that is on no province's list.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var id = maya.Observations.Single(o => o.Foundations == Goals).Id.ToString();
        var entry = await db.AuditLog.SingleAsync(e => e.EntityType == "Observation" && e.EntityId == id);
        Assert.Contains("Flight goals: Well-being, Play and playfulness", AuditWords.Describe(entry.EntityType, entry.Action, entry.Changes, null, province: Provinces.Alberta).Details);
        db.PlannedActivities.Add(new PlannedActivity
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Calgary.Centre.Id, RoomId = place.Calgary.Room.Id, Day = Today,
            Title = "Unknown", Foundations = (LearningFoundation)128, PlannedAtUtc = Now, PlannedByName = "Test",
        });
        var refused = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_PlannedActivities_Foundations", refused.InnerException?.Message);
    }

    [Fact]
    public async Task ImmunizationRecords_AreKept_ButNeverMissingOrDueInAlberta()
    {
        var place = await SavedPlaceAsync("Alberta immunization");
        var children = Children(Owner(place));
        async Task<Dictionary<string, string?>> FlagsAsync() => (await children.LoadListAsync()).SelectMany(c => c.Rooms).SelectMany(r => r.Children)
            .ToDictionary(c => c.DisplayName, c => c.Immunization?.Flag);

        Assert.Equal(new() { ["Maya Santos"] = null, ["Leo Santos"] = "No immunization record" }, await FlagsAsync());
        Assert.Equal(
            "Nothing on file. A child's record holds the immunization information the family gives, if any (Alta. Reg. 143/2008, Schedule 1, s. 22(1)(g)).",
            (await children.LoadChildAsync(place.Calgary.Child.Id))!.Immunization!.Text);

        // There are no exemptions to record, and no update falls due.
        Assert.Equal(["Choose what the centre received."],
            await children.RecordImmunizationAsync(place.Calgary.Child.Id, ImmunizationStatus.MedicalExemption, Today, null, null));
        Assert.Equal(["Leave the update's day empty: none is due here."],
            await children.RecordImmunizationAsync(place.Calgary.Child.Id, ImmunizationStatus.Record, Today, Today.AddYears(1), null));
        Assert.Empty(await children.RecordImmunizationAsync(place.Calgary.Child.Id, ImmunizationStatus.Record, Today.AddYears(-3), null, "From the health unit"));
        Assert.Empty(await children.RecordImmunizationAsync(place.Toronto.Child.Id, ImmunizationStatus.Record, Today.AddDays(-90), Today.AddDays(-1), null));

        Assert.Equal(new() { ["Maya Santos"] = null, ["Leo Santos"] = "Immunization record overdue" }, await FlagsAsync());
        var maya = (await children.LoadChildAsync(place.Calgary.Child.Id))!;
        Assert.Equal(("Immunization record received December 14, 2023.", ImmunizationAlert.None, Provinces.Alberta), (maya.Immunization!.Text, maya.Immunization.Alert, maya.Province));
    }

    [Fact]
    public async Task FireDrills_FollowTheFireCode_AndTorontosTheRegulation()
    {
        var place = await SavedPlaceAsync("Alberta drills");
        var drills = new DrillService(new SignedInDatabase(fixture, Owner(place)), new CurrentUser { User = Owner(place) }, new FixedTime(Now));

        var calgary = (await drills.LogAsync(place.Calgary.Centre.Id))!;
        var toronto = (await drills.LogAsync(place.Toronto.Centre.Id))!;

        // Both monthly, from different rules; only Ontario has a missing child drill.
        Assert.Equal(
            [("Fire drill: none yet in December 2026; due by December 31.", "National Fire Code – 2023 Alberta Edition, 2.8.3.2.")],
            calgary.Statuses.Select(s => (s.Text, s.Source)));
        Assert.Equal([SafetyDrillKind.FireDrill, SafetyDrillKind.MissingChildDrill], toronto.Statuses.Select(s => s.Kind));
        Assert.Contains("at least five years (National Fire Code – 2023 Alberta Edition, Division C, 2.2.1.2.)", calgary.Keeping, StringComparison.Ordinal);
        Assert.Contains("at least 12 months (O. Reg. 137/15, s. 68(1)(e))", toronto.Keeping, StringComparison.Ordinal);

        // A drill in October and none since: November was missed, and the drill's time is Calgary's.
        Assert.Empty(await drills.RecordAsync(place.Calgary.Centre.Id, new DrillInput(SafetyDrillKind.FireDrill, new(2026, 10, 6), new(10, 15), 2, 35, 12, 3, null)));
        calgary = (await drills.LogAsync(place.Calgary.Centre.Id))!;
        Assert.Equal(["November 2026"], Assert.Single(calgary.Statuses).Missed);
        Assert.Equal(new DateTimeOffset(2026, 10, 6, 16, 15, 0, TimeSpan.Zero), Assert.Single(calgary.Drills).HeldAtUtc);
        var gaps = (await Inspections(place).DashboardAsync(place.Calgary.Centre.Id, new(2026, 10, 1), Today))!;
        Assert.Single(gaps.Drills);
    }

    private InspectionService Inspections(Place place) =>
        new(new SignedInDatabase(fixture, Owner(place)), new CurrentUser { User = Owner(place) }, new FixedTime(Now));

    [Fact]
    public async Task TheInspectionPage_LooksOnlyForWhatTheProvinceAsks()
    {
        var place = await SavedPlaceAsync("Alberta inspection");
        var documents = Documents(Owner(place));

        // Neither centre has published a document or has a child's immunization record on file.
        var calgary = (await Inspections(place).DashboardAsync(place.Calgary.Centre.Id, Today.AddDays(-7), Today))!;
        var toronto = (await Inspections(place).DashboardAsync(place.Toronto.Centre.Id, Today.AddDays(-7), Today))!;
        Assert.Equal((Provinces.Ontario, 1, 2, 3), (toronto.Province, toronto.Immunizations.Count, toronto.DocumentsMissing.Count, toronto.Count));
        // Calgary's two gaps are the supervisor it hasn't recorded yet, and Maya's emergency record.
        Assert.Equal((Provinces.Alberta, 0, 0, 2), (calgary.Province, calgary.Immunizations.Count, calgary.DocumentsMissing.Count, calgary.Count));
        Assert.StartsWith("No program supervisor at Level 3 is on staff.", Assert.Single(calgary.Staffing).Text, StringComparison.Ordinal);
        Assert.Equal("Missing: a parent's phone number; an emergency contact who isn't a parent.", Assert.Single(calgary.EmergencyRecords!).Text);
        Assert.Null(toronto.EmergencyRecords);

        // A handbook is any centre's to publish; the program statement is Ontario's.
        Assert.Equal(["Choose a document from the list."],
            await documents.PublishAsync(place.Calgary.Centre.Id, DocumentKind.ProgramStatement, "Program statement", null, "statement.pdf", Pdf));
        foreach (var at in new[] { place.Calgary, place.Toronto })
        {
            Assert.Empty(await documents.PublishAsync(at.Centre.Id, DocumentKind.ParentHandbook, "Parent handbook", null, "handbook.pdf", Pdf));
        }
        // Published, it waits for Leo's family to sign; that Maya's hasn't is no gap in Calgary.
        toronto = (await Inspections(place).DashboardAsync(place.Toronto.Centre.Id, Today.AddDays(-7), Today))!;
        Assert.Equal([DocumentKind.ProgramStatement], toronto.DocumentsMissing);
        Assert.Equal(place.Toronto.Child.Id, Assert.Single(toronto.DocumentsUnsigned).ChildId);
        calgary = (await Inspections(place).DashboardAsync(place.Calgary.Centre.Id, Today.AddDays(-7), Today))!;
        Assert.Equal((0, 0, 2), (calgary.DocumentsMissing.Count, calgary.DocumentsUnsigned.Count, calgary.Count));
        var handbook = Assert.Single((await documents.ForCentreAsync(place.Calgary.Centre.Id)).Current);
        Assert.Equal((0, 1), (handbook.Signed, handbook.Families.Count));

        // Serious occurrences and their yearly analysis are Ontario's.
        var (database, currentUser) = (new SignedInDatabase(fixture, Owner(place)), new CurrentUser { User = Owner(place) });
        var occurrences = new SeriousOccurrenceService(database, currentUser, new FixedTime(Now));
        Assert.Null(await occurrences.ListAsync(place.Calgary.Centre.Id));
        Assert.NotNull(await occurrences.ListAsync(place.Toronto.Centre.Id));
        var analysis = new OccurrenceAnalysisService(database, currentUser, new FixedTime(Now));
        Assert.Null(await analysis.YearsAsync(place.Calgary.Centre.Id));
        Assert.NotNull(await analysis.YearsAsync(place.Toronto.Centre.Id));

        // Calgary's incidents to report are looked for in their place, until each step is recorded.
        var incidents = new ReportableIncidentService(database, currentUser, new FixedTime(Now));
        var id = (await incidents.StartAsync(place.Calgary.Centre.Id, new(ReportableIncidentKind.Closure, PoliceInvolved: false, DisruptedCare: false,
            Today, new TimeOnly(9, 0), Today, new TimeOnly(9, 0), "The furnace failed.", "Phoned every family."))).Id!.Value;
        Assert.Empty(await incidents.RecordStepAsync(id, new(ReportableIncidentStepKind.Reported, Today, new TimeOnly(9, 30))));
        calgary = (await Inspections(place).DashboardAsync(place.Calgary.Centre.Id, Today.AddDays(-7), Today))!;
        var gap = Assert.Single(calgary.ReportableIncidents);
        Assert.Equal((id, "Unexpected closure of the program", 2, 1, 3), (gap.IncidentId, gap.What, gap.ItemsLeft, calgary.SafetyCount, calgary.Count));
        Assert.Equal(
            "2 checklist items left. Reported December 14, 2026 at 9:30 AM ABT, 30 min after you became aware of it. The written report is due by the end of Wednesday, December 16, 2026.",
            InspectionRules.IncidentGapText(gap));
        foreach (var kind in new[] { ReportableIncidentStepKind.ParentsTold, ReportableIncidentStepKind.WrittenReport })
        {
            Assert.Empty(await incidents.RecordStepAsync(id, new(kind, Today, new TimeOnly(10, 0))));
        }
        calgary = (await Inspections(place).DashboardAsync(place.Calgary.Centre.Id, Today.AddDays(-7), Today))!;
        Assert.Equal((0, 2), (calgary.SafetyCount, calgary.Count));
    }
}
