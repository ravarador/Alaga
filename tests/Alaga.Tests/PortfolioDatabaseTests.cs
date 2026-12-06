using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Observations;
using Alaga.Web.Photos;
using Microsoft.AspNetCore.DataProtection;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.1, task 3: a child's portfolio as the family sees it, against SQL Server. The family
/// sees only the observations staff shared, newest first, without the other children's names; an
/// observation's photo shows only when every child in it has photo consent; another family, a
/// guardian who may not pick the child up, and staff (who use the office page) get nothing.
/// </summary>
[Collection(AspireAppCollection.Name)]
public sealed class PortfolioDatabaseTests(AspireAppFixture fixture) : IDisposable
{
    private static readonly byte[] PhonePhoto = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "phone-photo-turned.jpg"));

    private readonly string storeRoot = Path.Combine(Path.GetTempPath(), $"alaga-photos-{Guid.NewGuid():N}");

    private readonly PhotoLinks links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    public void Dispose()
    {
        if (Directory.Exists(storeRoot))
        {
            Directory.Delete(storeRoot, recursive: true);
        }
    }

    private sealed record Place(Organisation Organisation, Centre Centre, Room Room, Child Maya, Child Leo, AlagaUser Ana, AlagaUser Tunde, AlagaUser Daniel);

    /// <summary>Maya and Leo, checked in; Ana is Maya's guardian, Tunde Leo's, and Daniel Maya's but may not pick her up.</summary>
    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} centre", CreatedAtUtc = now };
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
        };
        Child Child(string first) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
            FirstName = first, LastName = "Test", DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        AlagaUser User(string displayName) => new()
        {
            Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@portfolio.test", Email = $"{Guid.NewGuid():N}@portfolio.test",
            DisplayName = displayName, CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, room, Child("Maya"), Child("Leo"), User("Ana Santos"), User("Tunde Okafor"), User("Daniel Santos"));
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.Users.AddRange(place.Ana, place.Tunde, place.Daniel);
            db.AddRange(organisation, centre, room, place.Maya, place.Leo);
            foreach (var (user, child, pickup) in new[]
            {
                (place.Ana, place.Maya, PickupPermission.MayPickUp), (place.Tunde, place.Leo, PickupPermission.MayPickUp),
                (place.Daniel, place.Maya, PickupPermission.MayNotPickUp),
            })
            {
                var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = user.DisplayName, UserId = user.Id, CreatedAtUtc = now };
                db.AddRange(contact, new ChildContact
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = contact.Id,
                    Relationship = "Parent", IsGuardian = true, Pickup = pickup, CreatedAtUtc = now,
                });
            }
            await db.SaveChangesAsync();
        }
        var educator = Person(place, Role.Educator);
        var attendance = new AttendanceService(new SignedInDatabase(fixture, educator), new CurrentUser { User = educator }, TimeProvider.System);
        foreach (var child in new[] { place.Maya, place.Leo })
        {
            Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(new AttendanceInput(
                Guid.NewGuid(), centre.Id, AttendanceKind.ChildCheckedIn, RecentTimes.MinutesAgo(10, now), ChildId: child.Id, RoomId: room.Id))).Outcome);
        }
        return place;
    }

    private static ClaimsPrincipal Person(Place place, Role role, Guid? userId = null)
    {
        var person = SignedInDatabase.Person(place.Organisation.Id, role, role is Role.Owner or Role.Parent ? null : place.Centre.Id, "Eve Educator");
        if (userId is { } id)
        {
            var identity = (ClaimsIdentity)person.Identity!;
            identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
        }
        return person;
    }

    private ChildrenService ChildrenFor(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, links, new FileSystemPhotoStore(storeRoot));

    private ObservationService ObservationsFor(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, links,
            new FamilyService(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, ChildrenFor(user), links, TimeProvider.System));

    private async Task<Guid> PhotoAsync(Place place, params Child[] children)
    {
        var educator = Person(place, Role.Educator);
        var photos = new ClassroomPhotoService(new SignedInDatabase(fixture, educator), new CurrentUser { User = educator }, TimeProvider.System,
            new FileSystemPhotoStore(storeRoot));
        var upload = new ClassroomPhotoUpload(Guid.NewGuid(), RecentTimes.MinutesAgo(5), place.Room.Id, children.Select(c => c.Id).ToList(), null, PhonePhoto);
        Assert.Equal(AttendanceOutcome.Stored, (await photos.SaveAsync(place.Centre.Id, upload)).Outcome);
        return upload.Id;
    }

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);

    [Fact]
    public async Task TheFamily_SeesTheSharedObservations_WithAPhotoOnlyWhenEveryChildInItHasConsent()
    {
        var place = await SavedPlaceAsync("Portfolio family");
        var mayaAndLeo = await PhotoAsync(place, place.Maya, place.Leo);
        var mayaAlone = await PhotoAsync(place, place.Maya);
        var educator = ObservationsFor(Person(place, Role.Educator));
        Assert.Empty(await educator.AddAsync(new ObservationInput(
            [place.Maya.Id, place.Leo.Id], Today.AddDays(-2), "Maya and Leo built a ramp together.", LearningFoundation.Belonging | LearningFoundation.Engagement, mayaAndLeo, SharedWithFamily: true)));
        Assert.Empty(await educator.AddAsync(new ObservationInput(
            [place.Maya.Id], Today, "Counted to ten while washing hands.", LearningFoundation.WellBeing, mayaAlone, SharedWithFamily: true)));
        Assert.Empty(await educator.AddAsync(new ObservationInput(
            [place.Maya.Id], Today.AddDays(-1), "Not for families yet.", LearningFoundation.Expression, null, SharedWithFamily: false)));

        // Maya's family agreed to photos; Leo's hasn't answered.
        await ChildrenFor(Person(place, Role.Director)).RecordPhotoConsentAsync(place.Maya.Id, isGiven: true, "Ana Santos");

        var ana = await ObservationsFor(Person(place, Role.Parent, place.Ana.Id)).ForFamilyAsync(place.Maya.Id);
        Assert.NotNull(ana);
        Assert.Equal(("Maya Test", "Maya"), (ana.ChildName, ana.FirstName));
        Assert.Equal(["Counted to ten while washing hands.", "Maya and Leo built a ramp together."], ana.Observations.Select(o => o.Text));
        Assert.Equal([Today, Today.AddDays(-2)], ana.Observations.Select(o => o.ObservedOn));
        Assert.Equal(["Well-being"], ana.Observations[0].Foundations);
        Assert.Equal(["Belonging", "Engagement"], ana.Observations[1].Foundations);
        // Her own photo shows; the one with Leo doesn't, until Leo's family agrees.
        Assert.NotNull(ana.Observations[0].PhotoUrl);
        Assert.Null(ana.Observations[1].PhotoUrl);

        await ChildrenFor(Person(place, Role.Director)).RecordPhotoConsentAsync(place.Leo.Id, isGiven: true, "Tunde Okafor");
        var tunde = await ObservationsFor(Person(place, Role.Parent, place.Tunde.Id)).ForFamilyAsync(place.Leo.Id);
        Assert.NotNull(Assert.Single(tunde!.Observations).PhotoUrl);
        Assert.NotNull((await ObservationsFor(Person(place, Role.Parent, place.Ana.Id)).ForFamilyAsync(place.Maya.Id))!.Observations[1].PhotoUrl);

        // Unshared: it goes from both families' pages.
        var shared = Assert.Single((await educator.ForChildAsync(place.Leo.Id))!.Observations);
        Assert.True(await educator.SetSharedAsync(shared.Id, shared: false));
        Assert.Empty((await ObservationsFor(Person(place, Role.Parent, place.Tunde.Id)).ForFamilyAsync(place.Leo.Id))!.Observations);
        Assert.Equal(["Counted to ten while washing hands."],
            (await ObservationsFor(Person(place, Role.Parent, place.Ana.Id)).ForFamilyAsync(place.Maya.Id))!.Observations.Select(o => o.Text));
    }

    [Fact]
    public async Task AnotherFamily_AGuardianWhoMayNotPickUp_AndStaff_SeeNoPortfolio()
    {
        var place = await SavedPlaceAsync("Portfolio guarded");
        var other = await SavedPlaceAsync("Portfolio elsewhere");
        Assert.Empty(await ObservationsFor(Person(place, Role.Educator)).AddAsync(new ObservationInput(
            [place.Maya.Id], Today, "Sang a song.", LearningFoundation.Expression, null, SharedWithFamily: true)));

        Assert.Null(await ObservationsFor(Person(place, Role.Parent, place.Tunde.Id)).ForFamilyAsync(place.Maya.Id));
        Assert.Null(await ObservationsFor(Person(place, Role.Parent, place.Daniel.Id)).ForFamilyAsync(place.Maya.Id));
        Assert.Null(await ObservationsFor(Person(place, Role.Director)).ForFamilyAsync(place.Maya.Id));
        // A parent of another organisation, even with Ana's user id, sees nothing of it.
        Assert.Null(await ObservationsFor(Person(other, Role.Parent, place.Ana.Id)).ForFamilyAsync(place.Maya.Id));
        Assert.Single((await ObservationsFor(Person(place, Role.Parent, place.Ana.Id)).ForFamilyAsync(place.Maya.Id))!.Observations);
    }
}
