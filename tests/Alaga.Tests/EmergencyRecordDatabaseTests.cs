using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Inspection;
using Alaga.Web.Safety;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 8, against SQL Server: a Calgary centre's emergency records come from its
/// children's files, room by room, for its managers to print and for its tablets. A Toronto centre of
/// the same organisation has none, and nobody else sees them.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class EmergencyRecordDatabaseTests(AspireAppFixture fixture)
{
    // Monday, December 14, 2026, 10:00 AM in Calgary.
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 16, 0, 0, TimeSpan.Zero);

    private static readonly DateOnly Today = new(2026, 12, 14);

    private static readonly IPasswordHasher<StaffMember> Hasher = new PasswordHasher<StaffMember>();

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed record Place(Organisation Organisation, Centre Calgary, Room Poplar, Room Birch, Child Maya, Child Leo, Child Zoe, Centre Toronto, Room Maples, Child Noah);

    /// <summary>
    /// Calgary has Maya with everything on file, Leo without an emergency contact, and Zoe, who starts
    /// in January, with nobody on file and no room yet. Toronto has Noah, with Maya's family.
    /// </summary>
    private async Task<Place> SavedPlaceAsync(string name)
    {
        var made = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = made };
        Centre Centre(string city, string province, string zone) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} {city}", Province = province, TimeZoneId = zone, CreatedAtUtc = made,
        };
        Room Room(Centre at, string room, AgeGroup ageGroup) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = at.Id, Name = room, AgeGroup = ageGroup, LicensedCapacity = 12, CreatedAtUtc = made,
        };
        Child Child(Centre at, Room? room, string first, string last, DateOnly? starts = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = at.Id, RoomId = room?.Id, FirstName = first, LastName = last,
            DateOfBirth = new DateOnly(2024, 9, 14), StartDate = starts ?? new DateOnly(2026, 9, 1), CreatedAtUtc = made,
        };
        var calgary = Centre("Calgary", Provinces.Alberta, "America/Edmonton");
        var toronto = Centre("Toronto", Provinces.Ontario, "America/Toronto");
        var poplar = Room(calgary, "Poplar", AgeGroup.DayCare19MonthsTo2Years);
        var maples = Room(toronto, "Maples", AgeGroup.Toddler);
        var place = new Place(
            organisation, calgary, poplar, Room(calgary, "Birch", AgeGroup.DayCare3Years),
            Child(calgary, poplar, "Maya", "Santos"), Child(calgary, poplar, "Leonardo", "Okafor"), Child(calgary, null, "Zoe", "Chen", new DateOnly(2027, 1, 4)),
            toronto, maples, Child(toronto, maples, "Noah", "Martin"));
        place.Leo.PreferredName = "Leo";

        Contact Person(string fullName, string? phone) => new() { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = fullName, Phone = phone, CreatedAtUtc = made };
        ChildContact Link(Child child, Contact contact, string relationship, bool guardian = false, bool emergency = false, PickupPermission pickup = PickupPermission.MayPickUp) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = contact.Id, Relationship = relationship,
            IsGuardian = guardian, IsEmergencyContact = emergency, Pickup = pickup, CreatedAtUtc = made,
        };
        var (ana, daniel, ben, uma, femi) = (
            Person("Ana Santos", "403-555-0101"), Person("Daniel Santos", null), Person("Ben Okafor", "587-555-0102"), Person("Uma Singh", "825-555-0103"), Person("Femi Okafor", "403-555-0104"));
        ImmunizationRecord Record(DateOnly received, string note, int daysAgo) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = place.Maya.Id, Status = ImmunizationStatus.Record, ReceivedOn = received, Note = note,
            RecordedAtUtc = made.AddDays(-daysAgo), RecordedByName = "Dana Fox",
        };

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, calgary, toronto, poplar, place.Birch, maples, place.Maya, place.Leo, place.Zoe, place.Noah, ana, daniel, ben, uma, femi);
        foreach (var child in new[] { place.Maya, place.Noah })
        {
            // Ana is a guardian and an emergency contact; Uma only picks up.
            db.AddRange(
                Link(child, ana, "Mother", guardian: true, emergency: true), Link(child, daniel, "Father", guardian: true, pickup: PickupPermission.MayNotPickUp),
                Link(child, ben, "Neighbour", emergency: true), Link(child, uma, "Aunt"));
        }
        db.Add(Link(place.Leo, femi, "Father", guardian: true));
        db.AddRange(
            new HealthAlert { Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = place.Maya.Id, Kind = HealthAlertKind.MedicalCondition, Name = "Asthma", CreatedAtUtc = made },
            new HealthAlert { Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = place.Maya.Id, Kind = HealthAlertKind.Allergy, Name = "Peanuts", IsSevere = true, Instructions = "EpiPen in the red bag", CreatedAtUtc = made },
            Record(new DateOnly(2025, 9, 2), "Due at 18 months", 400), Record(new DateOnly(2026, 3, 3), "Up to date at 18 months", 200));
        await db.SaveChangesAsync();
        return place;
    }

    private EmergencyRecordService Records(ClaimsPrincipal user) => new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new FixedTime(Now));

    private static ClaimsPrincipal Owner(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Owner, centreId: null, "Olive Owner");

    [Fact]
    public async Task TheRecords_ComeFromTheChildrensFiles_RoomByRoom()
    {
        var place = await SavedPlaceAsync("Emergency files");

        var records = (await Records(Owner(place)).ForCentreAsync(place.Calgary.Id))!;

        Assert.Equal((place.Calgary.Name, Provinces.Alberta, 3), (records.CentreName, records.Province, records.Total));
        Assert.Equal(
            ["Birch: ", "Poplar: Leonardo Okafor, Maya Santos", "No room yet: Zoe Chen"],
            records.Rooms.Select(r => $"{r.Name}: {string.Join(", ", r.Children.Select(c => c.ChildName))}"));
        var (leo, maya) = (records.Rooms[1].Children[0], records.Rooms[1].Children[1]);
        var zoe = Assert.Single(records.Rooms[2].Children);

        // Ana is listed once, as a parent; Uma, who only picks Maya up, isn't listed.
        Assert.Equal([new("Ana Santos", "Mother", "403-555-0101"), new("Daniel Santos", "Father", null, MayNotPickUp: true)], maya.Parents);
        Assert.Equal([new("Ben Okafor", "Neighbour", "587-555-0102")], maya.Contacts);
        Assert.Equal(["Daniel Santos"], maya.NeverReleaseTo.Select(p => p.Name));
        // The severe allergy first, and the immunization record noted last.
        Assert.Equal([new("Allergy", "Peanuts", true, "EpiPen in the red bag"), new("Medical condition", "Asthma", false, null)], maya.Health);
        Assert.Equal("Record received March 3, 2026. Up to date at 18 months", maya.Immunization);
        Assert.Equal((null, new DateOnly(2024, 9, 14), null), (maya.GoesBy, maya.DateOfBirth, maya.StartsOn));
        Assert.Equal(("Leo", null, null), (leo.GoesBy, leo.StartsOn, leo.Immunization));
        Assert.Equal(new DateOnly(2027, 1, 4), zoe.StartsOn);

        Assert.Equal(
            [
                ("Leonardo Okafor", "Poplar", "Missing: an emergency contact who isn't a parent."),
                ("Zoe Chen", "No room yet", "Missing: a parent's name and phone number; an emergency contact who isn't a parent."),
            ],
            records.Gaps.Select(g => (g.ChildName, g.RoomName, g.Text)));
    }

    [Fact]
    public async Task OnlyTheCentresManagers_SeeThem_AndOnlyInAlberta()
    {
        var place = await SavedPlaceAsync("Emergency access");
        var stranger = await SavedPlaceAsync("Emergency strangers");
        ClaimsPrincipal Person(Role role, Centre at) => SignedInDatabase.Person(place.Organisation.Id, role, at.Id);

        foreach (var manager in new[] { Owner(place), Person(Role.Director, place.Calgary) })
        {
            Assert.NotNull(await Records(manager).ForCentreAsync(place.Calgary.Id));
            Assert.NotNull(await Records(manager).PdfAsync(place.Calgary.Id, new EmergencySheet(place.Poplar.Id)));
        }
        foreach (var other in new[]
        {
            Person(Role.Educator, place.Calgary), Person(Role.Director, place.Toronto), Person(Role.Parent, place.Calgary), Owner(stranger),
        })
        {
            Assert.Null(await Records(other).ForCentreAsync(place.Calgary.Id));
            Assert.Null(await Records(other).PdfAsync(place.Calgary.Id, new EmergencySheet(place.Poplar.Id)));
        }

        // Ontario doesn't ask for them.
        Assert.Null(await Records(Owner(place)).ForCentreAsync(place.Toronto.Id));
        Assert.Null(await Records(Owner(place)).PdfAsync(place.Toronto.Id, new EmergencySheet(place.Maples.Id)));
    }

    [Fact]
    public async Task ASheet_IsForARoom_ForTheChildrenWithoutOne_OrForEveryRoom()
    {
        var place = await SavedPlaceAsync("Emergency sheets");
        var records = Records(Owner(place));

        var poplar = (await records.PdfAsync(place.Calgary.Id, new EmergencySheet(place.Poplar.Id)))!;
        Assert.Equal("poplar-emergency-records-2026-12-14.pdf", poplar.FileName);
        Assert.Equal([["Leonardo Okafor", "Maya Santos"]], ChildrenOn(poplar.Content));

        var without = (await records.PdfAsync(place.Calgary.Id, new EmergencySheet(null)))!;
        Assert.Equal("no-room-yet-emergency-records-2026-12-14.pdf", without.FileName);
        Assert.Equal([["Zoe Chen"]], ChildrenOn(without.Content));

        // Every room's, one after another; Birch has no children, so no page.
        var every = (await records.PdfAsync(place.Calgary.Id, null))!;
        Assert.Equal("emergency-sheets-calgary-emergency-records-2026-12-14.pdf", every.FileName);
        Assert.Equal([["Leonardo Okafor", "Maya Santos"], ["Zoe Chen"]], ChildrenOn(every.Content));

        // A room with no children, one of another centre, and one that isn't there.
        foreach (var room in new[] { place.Birch.Id, place.Maples.Id, Guid.NewGuid() })
        {
            Assert.Null(await records.PdfAsync(place.Calgary.Id, new EmergencySheet(room)));
        }

        List<List<string>> ChildrenOn(byte[] pdf)
        {
            using var document = PdfDocument.Open(pdf);
            return document.GetPages().Select(page =>
            {
                var text = string.Join(" ", page.GetWords().Select(w => w.Text));
                Assert.Contains("911", text, StringComparison.Ordinal);
                return new[] { place.Leo, place.Maya, place.Zoe, place.Noah }.Select(c => $"{c.FirstName} {c.LastName}").Where(n => text.Contains(n, StringComparison.Ordinal)).ToList();
            }).ToList();
        }
    }

    [Fact]
    public async Task ATabletsDay_HasEveryChildsRecord_InAlbertaOnly()
    {
        var place = await SavedPlaceAsync("Emergency tablets");

        var calgary = (await DayOnATabletAsync(place, place.Calgary)).EmergencyRecords!;
        var toronto = await DayOnATabletAsync(place, place.Toronto);

        Assert.Equal(["Leonardo Okafor", "Maya Santos", "Zoe Chen"], calgary.Select(r => r.ChildName));
        var maya = calgary[1];
        Assert.Equal(place.Maya.Id, maya.ChildId);
        Assert.Equal(["403-555-0101", null], maya.Parents.Select(p => p.Phone));
        Assert.Equal(["Ben Okafor"], maya.Contacts.Select(p => p.Name));
        Assert.Equal(["Peanuts", "Asthma"], maya.Health.Select(h => h.Name));
        Assert.Null(toronto.EmergencyRecords);
        Assert.Equal(["Noah Martin"], toronto.Children.Select(c => c.Name));
    }

    /// <summary>What a classroom tablet of the centre loads, unlocked by a staff member. A tablet unlocks by the real clock.</summary>
    private async Task<ClassroomDay> DayOnATabletAsync(Place place, Centre centre)
    {
        var grace = new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = centre.Id, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.Add(grace);
            await db.SaveChangesAsync();
        }
        var director = SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Test director");
        var tablets = new TabletService(new SignedInDatabase(fixture, director), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = director }, Hasher, TimeProvider.System);
        var tablet = (await tablets.IdentifyAsync(await tablets.RegisterAsync(centre.Id, "Test tablet")))!;
        await tablets.SetPinAsync(grace.Id, "2468");
        var unlocked = (await tablets.UnlockAsync(tablet, grace.Id, "2468")).Principal!;
        var (database, currentUser) = (new SignedInDatabase(fixture, unlocked), new CurrentUser { User = unlocked });
        return await new ServerClassroomStore(
            database, currentUser, new AttendanceService(database, currentUser, TimeProvider.System),
            new TabletService(database, await fixture.DatabaseOptionsAsync(), currentUser, Hasher, TimeProvider.System)).LoadDayAsync();
    }

    [Fact]
    public async Task TheInspectionPage_ListsWhatIsMissing_OnceAChildHasStarted()
    {
        var place = await SavedPlaceAsync("Emergency inspection");
        InspectionService Inspections() => new(new SignedInDatabase(fixture, Owner(place)), new CurrentUser { User = Owner(place) }, new FixedTime(Now));

        // Zoe starts in January, so only Leo's is a gap.
        var before = (await Inspections().DashboardAsync(place.Calgary.Id, Today, Today))!;
        Assert.Equal([("Leonardo Okafor", "Missing: an emergency contact who isn't a parent.")], before.EmergencyRecords!.Select(g => (g.ChildName, g.Text)));
        Assert.Null((await Inspections().DashboardAsync(place.Toronto.Id, Today, Today))!.EmergencyRecords);

        // Someone without a number isn't enough, and with one the gap is gone.
        var aunt = new Contact { Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, FullName = "Ife Okafor", CreatedAtUtc = DateTimeOffset.UtcNow };
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.AddRange(aunt, new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = place.Leo.Id, ContactId = aunt.Id, Relationship = "Aunt", IsEmergencyContact = true, CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal(["Missing: the emergency contact's phone number."], (await Inspections().DashboardAsync(place.Calgary.Id, Today, Today))!.EmergencyRecords!.Select(g => g.Text));
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            await db.Contacts.Where(c => c.Id == aunt.Id).ExecuteUpdateAsync(c => c.SetProperty(x => x.Phone, "403-555-0105"));
        }
        var after = (await Inspections().DashboardAsync(place.Calgary.Id, Today, Today))!;
        Assert.Empty(after.EmergencyRecords!);
        Assert.Equal(before.Count - 1, after.Count);
    }
}
