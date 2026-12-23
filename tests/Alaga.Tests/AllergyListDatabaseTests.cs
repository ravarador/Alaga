using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Inspection;
using Alaga.Web.Menus;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Gaps in the plan, task 10, against SQL Server: a centre's list of allergies and food restrictions comes
/// from its children's records, the centre says when it is up, and hears when that one is out of date.
/// Nobody else sees a centre's list or says it is up, and when one was put up stays on record.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AllergyListDatabaseTests(AspireAppFixture fixture)
{
    // A Tuesday, in Toronto (UTC-5).
    private static readonly DateOnly Today = new(2027, 1, 12);

    private static DateTimeOffset At(int hour, DateOnly? day = null) =>
        new DateTimeOffset((day ?? Today).ToDateTime(new(hour, 0)), TimeSpan.FromHours(-5)).ToUniversalTime();

    /// <summary>A clock that moves on a little each time it is read, so a list put up after another is the later one.</summary>
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now = Now.AddMilliseconds(1);
    }

    /// <summary>
    /// Maya is a Busy Bee with a severe allergy, a food restriction and asthma, and goes by Maddie. Leo is in Tiny Steps
    /// and can't have eggs. Nia has no room and starts on Friday; Theo starts in February. Zoe has asthma only.
    /// </summary>
    private sealed record Place(Guid OrganisationId, Guid Centre, Guid West, Guid Maya, Guid Leo, Guid Nia, Guid Zoe)
    {
        public Clock Clock { get; } = new(At(9));

        public ClaimsPrincipal Director { get; } = SignedInDatabase.Person(OrganisationId, Role.Director, Centre, "Dana Director");
    }

    private static HealthAlert Alert(Child child, HealthAlertKind kind, string name, bool severe = false) => new()
    {
        Id = Guid.NewGuid(), OrganisationId = child.OrganisationId, ChildId = child.Id, Kind = kind, Name = name, IsSevere = severe, CreatedAtUtc = At(6),
    };

    private async Task<Place> SavedPlaceAsync(string name, string province = Provinces.Ontario)
    {
        var (now, id) = (At(6), Guid.NewGuid());
        Centre Centre(string named) => new() { Id = Guid.NewGuid(), OrganisationId = id, Name = named, Province = province, TimeZoneId = "America/Toronto", CreatedAtUtc = now };
        var (centre, west) = (Centre($"{name} main"), Centre($"{name} west"));
        Room Room(string named, AgeGroup group) => new() { Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, Name = named, AgeGroup = group, LicensedCapacity = 10, CreatedAtUtc = now };
        var (tiny, busy) = province == Provinces.Ontario
            ? (Room("Tiny Steps", AgeGroup.Infant), Room("Busy Bees", AgeGroup.Toddler))
            : (Room("Tiny Steps", AgeGroup.Infant12To18Months), Room("Busy Bees", AgeGroup.DayCare19MonthsTo2Years));
        Child Child(string first, string last, Room? room, DateOnly? starts, Centre? at = null, string? goesBy = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = (at ?? centre).Id, RoomId = room?.Id, FirstName = first, LastName = last, PreferredName = goesBy,
            DateOfBirth = new(2025, 1, 1), StartDate = starts, CreatedAtUtc = now,
        };
        var (maya, leo) = (Child("Maya", "Santos", busy, new(2026, 9, 1), goesBy: "Maddie"), Child("Leo", "Okafor", tiny, null));
        var (nia, theo) = (Child("Nia", "Bello", null, new(2027, 1, 15)), Child("Theo", "Brandt", busy, new(2027, 2, 1)));
        var (zoe, wes) = (Child("Zoe", "Lee", busy, new(2026, 9, 1)), Child("Wes", "Webb", null, new(2026, 9, 1), west));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(new Organisation { Id = id, Name = name, CreatedAtUtc = now }, centre, west, tiny, busy, maya, leo, nia, theo, zoe, wes);
        db.AddRange(
            Alert(maya, HealthAlertKind.DietaryNeed, "No pork"), Alert(maya, HealthAlertKind.Allergy, "Peanuts", severe: true), Alert(maya, HealthAlertKind.MedicalCondition, "Asthma"),
            Alert(leo, HealthAlertKind.Allergy, "Eggs"), Alert(nia, HealthAlertKind.Allergy, "Milk"), Alert(theo, HealthAlertKind.Allergy, "Soy"),
            Alert(zoe, HealthAlertKind.MedicalCondition, "Asthma", severe: true), Alert(wes, HealthAlertKind.Allergy, "Sesame", severe: true));
        await db.SaveChangesAsync();
        return new Place(id, centre.Id, west.Id, maya.Id, leo.Id, nia.Id, zoe.Id);
    }

    private AllergyListService Lists(Place place, ClaimsPrincipal? user = null) =>
        new(new SignedInDatabase(fixture, user ?? place.Director), new CurrentUser { User = user ?? place.Director }, place.Clock);

    private async Task<AllergyListView> ListAsync(Place place) => (await Lists(place).ForCentreAsync(place.Centre))!;

    private async Task<InspectionDashboard> InspectionAsync(Place place, Guid? centre = null, ClaimsPrincipal? user = null) =>
        (await new InspectionService(new SignedInDatabase(fixture, user ?? place.Director), new CurrentUser { User = user ?? place.Director }, place.Clock)
            .DashboardAsync(centre ?? place.Centre, Today, Today))!;

    private static string[] Read(AllergyListView list) =>
        [.. list.Children.Select(c => $"{c.RoomName ?? "none"}: {c.Name}{(c.StartsOn is null ? "" : $", {AllergyListWords.Starts(c)}")}, {string.Join(", ", c.Items.Select(AllergyListWords.Describe))}")];

    private async Task ChangeAsync(Func<Alaga.Data.AlagaDbContext, Task> change)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        await change(db);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ACentrePutsUpItsList_AndHearsWhenThatOneIsOutOfDate()
    {
        var place = await SavedPlaceAsync("Allergies up");

        var list = await ListAsync(place);
        Assert.Equal(
            [
                "Busy Bees: Maya (Maddie) Santos, Allergy: Peanuts (severe), Dietary need: No pork",
                "Tiny Steps: Leo Okafor, Allergy: Eggs",
                "none: Nia Bello, Starts January 15, 2027, Allergy: Milk",
            ],
            Read(list));
        Assert.Equal((AllergyListStanding.NotUp, true, "Nobody has said yet that the list is up."), (list.Standing, list.IsToDo, list.StandingText));

        // A list that changed while it was open isn't the one that was printed.
        Assert.Equal("The list changed while you had it open. Print it again, and put that one up.", await Lists(place).PutUpAsync(place.Centre, new string('0', 64)));
        Assert.Null((await ListAsync(place)).Posted);

        Assert.Null(await Lists(place).PutUpAsync(place.Centre, list.Fingerprint));
        list = await ListAsync(place);
        Assert.Equal((AllergyListStanding.UpToDate, false), (list.Standing, list.IsToDo));
        Assert.Equal("Dana Director put it up on January 12, 2027. Nothing on it has changed since.", list.StandingText);
        // Said twice, it stands once.
        Assert.Null(await Lists(place).PutUpAsync(place.Centre, list.Fingerprint));

        // On Nia's first day the list on the wall is still right.
        place.Clock.Now = At(9, new(2027, 1, 15));
        list = await ListAsync(place);
        Assert.Equal("none: Nia Bello, Allergy: Milk", Read(list)[2]);
        Assert.Equal(AllergyListStanding.UpToDate, list.Standing);

        // A new allergy, a child's other room and a child who is about to start each make it another list.
        await ChangeAsync(async db => db.Add(Alert(await db.Children.SingleAsync(c => c.Id == place.Leo), HealthAlertKind.Allergy, "Kiwi")));
        list = await ListAsync(place);
        Assert.Equal(("Tiny Steps: Leo Okafor, Allergy: Eggs, Allergy: Kiwi", AllergyListStanding.Changed), (Read(list)[1], list.Standing));
        Assert.Equal("The list has changed since Dana Director put it up on January 12, 2027. Print it again and replace every copy.", list.StandingText);
        Assert.Null(await Lists(place).PutUpAsync(place.Centre, list.Fingerprint));
        await ChangeAsync(async db => (await db.Children.SingleAsync(c => c.Id == place.Nia)).RoomId = (await db.Rooms.SingleAsync(r => r.CentreId == place.Centre && r.Name == "Busy Bees")).Id);
        list = await ListAsync(place);
        Assert.Equal(["Busy Bees: Maya (Maddie) Santos", "Busy Bees: Nia Bello", "Tiny Steps: Leo Okafor"], Read(list).Select(line => line.Split(',')[0]));
        Assert.Equal(AllergyListStanding.Changed, list.Standing);
        Assert.Null(await Lists(place).PutUpAsync(place.Centre, list.Fingerprint));
        place.Clock.Now = At(9, new(2027, 1, 24));
        Assert.Equal(AllergyListStanding.UpToDate, (await ListAsync(place)).Standing);
        place.Clock.Now = At(9, new(2027, 1, 25));
        list = await ListAsync(place);
        Assert.Equal(("Busy Bees: Theo Brandt", AllergyListStanding.Changed), (Read(list)[2].Split(',')[0], list.Standing));

        // With nobody on it any more, every copy comes down, and then there is nothing to do.
        await ChangeAsync(db => db.HealthAlerts.Where(a => a.Child.CentreId == place.Centre && a.Kind != HealthAlertKind.MedicalCondition).ExecuteDeleteAsync());
        list = await ListAsync(place);
        Assert.Equal((0, AllergyListStanding.ToTakeDown, true), (list.Children.Count, list.Standing, list.IsToDo));
        Assert.Null(await Lists(place).PutUpAsync(place.Centre, list.Fingerprint));
        list = await ListAsync(place);
        Assert.Equal((AllergyListStanding.NothingToPutUp, false), (list.Standing, list.IsToDo));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
        Assert.Equal([3, 3, 3, 0], await db.AllergyListPostings.Where(p => p.CentreId == place.Centre).OrderBy(p => p.PostedAtUtc).ThenBy(p => p.Children == 0).Select(p => p.Children).ToListAsync());
        var owner = SignedInDatabase.Person(place.OrganisationId, Role.Owner, null);
        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, owner), new CurrentUser { User = owner }).PageAsync(null);
        Assert.Equal(3, lines.Count(l => l.Summary == "Allergy list put up" && l.Details.SequenceEqual(["3 children are on it", "By: Dana Director"])));
        Assert.Single(lines, l => l.Summary == "Allergy list taken down: no child is on it any more");
    }

    [Fact]
    public async Task Inspection_ListsAListThatIsntRight_WhereTheProvinceAsksForIt_OrACentreHasOne()
    {
        var place = await SavedPlaceAsync("Allergies inspected");
        var before = await InspectionAsync(place);
        Assert.Equal((1, "Nobody has said yet that the list is up."), (before.AllergyListCount, before.AllergyList!.StandingText));

        Assert.Null(await Lists(place).PutUpAsync(place.Centre, before.AllergyList.Fingerprint));
        var after = await InspectionAsync(place);
        Assert.Equal((0, before.Count - 1), (after.AllergyListCount, after.Count));

        // A plan for a severe allergy that isn't in the child's record: the list lacks it (the ministry's manual, part 6).
        await ChangeAsync(db =>
        {
            db.IndividualPlans.Add(new IndividualPlan
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, ChildId = place.Leo, SevereAllergy = true, MedicalNeed = false,
                Condition = "Eggs, anaphylaxis", Signs = "Hives", Steps = "Auto-injector, then 911", CreatedAtUtc = At(8), CreatedByName = "Dana Director",
            });
            return Task.CompletedTask;
        });
        var planned = await InspectionAsync(place);
        Assert.Equal([(place.Leo, "Leo Okafor")], planned.AllergyList!.NotOnList);
        Assert.Equal(1, planned.AllergyListCount);
        await ChangeAsync(db => db.HealthAlerts.Where(a => a.ChildId == place.Leo).ExecuteUpdateAsync(a => a.SetProperty(x => x.IsSevere, true)));
        planned = await InspectionAsync(place);
        Assert.Equal((0, AllergyListStanding.Changed, 1), (planned.AllergyList!.NotOnList.Count, planned.AllergyList.Standing, planned.AllergyListCount));

        // Alberta asks for no such list, so nothing is said until a centre there has put one up.
        var calgary = await SavedPlaceAsync("Allergies Calgary", Provinces.Alberta);
        Assert.Null((await InspectionAsync(calgary)).AllergyList);
        var list = await ListAsync(calgary);
        Assert.Equal((AllergyListStanding.NotUp, false), (list.Standing, list.IsToDo));
        Assert.Null(await Lists(calgary).PutUpAsync(calgary.Centre, list.Fingerprint));
        Assert.Equal(0, (await InspectionAsync(calgary)).AllergyListCount);
        await ChangeAsync(async db => db.Add(Alert(await db.Children.SingleAsync(c => c.Id == calgary.Leo), HealthAlertKind.Allergy, "Kiwi")));
        Assert.Equal(1, (await InspectionAsync(calgary)).AllergyListCount);
    }

    [Fact]
    public async Task NobodyElse_SeesACentresList_OrSaysItIsUp_AndWhenItWasPutUpStays()
    {
        var (place, elsewhere) = (await SavedPlaceAsync("Allergies guarded"), await SavedPlaceAsync("Allergies stranger"));
        var list = await ListAsync(place);
        Assert.Null(await Lists(place).PutUpAsync(place.Centre, list.Fingerprint));
        foreach (var stranger in new[]
        {
            SignedInDatabase.Person(place.OrganisationId, Role.Educator, place.Centre), SignedInDatabase.Person(place.OrganisationId, Role.Parent, null),
            SignedInDatabase.Person(place.OrganisationId, Role.BillingAdmin, null), SignedInDatabase.Person(place.OrganisationId, Role.Director, place.West), elsewhere.Director,
        })
        {
            Assert.Null(await Lists(place, stranger).ForCentreAsync(place.Centre));
            Assert.Equal(MenuService.NotAllowed, await Lists(place, stranger).PutUpAsync(place.Centre, list.Fingerprint));
            Assert.Null(await new MenuService(new SignedInDatabase(fixture, stranger), new CurrentUser { User = stranger }, place.Clock).ToPutUpAsync(place.Centre, new(2027, 1, 11)));
        }
        foreach (var (role, centre) in new[] { (Role.Owner, (Guid?)null), (Role.RegionalManager, place.Centre) })
        {
            Assert.Equal(list.Fingerprint, (await Lists(place, SignedInDatabase.Person(place.OrganisationId, role, centre)).ForCentreAsync(place.Centre))!.Fingerprint);
        }

        await using (var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(elsewhere.OrganisationId)))
        {
            Assert.Equal(0, await theirs.AllergyListPostings.IgnoreQueryFilters().CountAsync(p => p.CentreId == place.Centre));
            theirs.Add(new AllergyListPosting
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, PostedAtUtc = At(8), PostedByName = "Outsider", Children = 1, Fingerprint = list.Fingerprint,
            });
            await Assert.ThrowsAsync<TenantViolationException>(() => theirs.SaveChangesAsync());
            // Even past the app's own check, the database refuses another organisation's row (33504: a security policy's block predicate).
            var blocked = await Assert.ThrowsAsync<SqlException>(() => theirs.Database.ExecuteSqlRawAsync(
                "INSERT INTO AllergyListPostings (Id, OrganisationId, CentreId, PostedAtUtc, PostedByName, Children, Fingerprint) VALUES (NEWID(), {0}, {1}, SYSUTCDATETIME(), 'Outsider', 1, {2})",
                place.OrganisationId, place.Centre, list.Fingerprint));
            Assert.Equal(33504, blocked.Number);
        }

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        foreach (var change in new[] { "UPDATE AllergyListPostings SET Children = 9 WHERE CentreId = {0}", "DELETE FROM AllergyListPostings WHERE CentreId = {0}" })
        {
            var refused = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(change, place.Centre));
            Assert.Equal((51000, "When an allergy list was put up can't be changed or deleted."), (refused.Number, refused.Message));
        }
        Assert.Equal(3, await db.AllergyListPostings.Where(p => p.CentreId == place.Centre).Select(p => p.Children).SingleAsync());
    }

    [Fact]
    public async Task TheMenuToPutUp_IsTheWeekAskedForAndTheNext_AsTheyAreSaved()
    {
        var place = await SavedPlaceAsync("Allergies menu");
        var monday = new DateOnly(2027, 1, 11);
        var menus = new MenuService(new SignedInDatabase(fixture, place.Director), new CurrentUser { User = place.Director }, place.Clock);
        Assert.Null(await menus.SaveWeekAsync(place.Centre, monday, [new(monday, MealKind.Lunch, "Lentil soup")]));
        Assert.Null(await menus.SaveWeekAsync(place.Centre, monday.AddDays(7), [new(monday.AddDays(8), MealKind.Lunch, "Rice and beans")]));

        var menu = (await menus.ToPutUpAsync(place.Centre, monday))!;

        Assert.Equal(("Allergies menu main", "America/Toronto"), (menu.CentreName, menu.TimeZoneId));
        Assert.Equal([monday, monday.AddDays(7)], menu.Weeks.Select(w => w.Monday));
        Assert.Equal(["Lentil soup", "Rice and beans"], menu.Weeks.SelectMany(w => w.Cells).Select(c => c.Food));
        // A week starts on a Monday.
        Assert.Null(await menus.ToPutUpAsync(place.Centre, monday.AddDays(1)));
    }
}
