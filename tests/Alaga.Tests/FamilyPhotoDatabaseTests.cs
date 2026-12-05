using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Microsoft.AspNetCore.DataProtection;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.4, task 3: the photos a family sees, against SQL Server. A family sees a photo only
/// when their child is in it and every child in it has consent, read when the page is opened; the
/// day's photos are in the sent report; each link works only for the parent it was made for, and
/// stops working after 15 minutes.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class FamilyPhotoDatabaseTests(AspireAppFixture fixture) : IDisposable
{
    private static readonly byte[] PhonePhoto = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "phone-photo-turned.jpg"));

    private readonly string storeRoot = Path.Combine(Path.GetTempPath(), $"alaga-photos-{Guid.NewGuid():N}");

    private readonly MovableTime time = new();

    private readonly IDataProtectionProvider dataProtection = new EphemeralDataProtectionProvider();

    public void Dispose()
    {
        if (Directory.Exists(storeRoot))
        {
            Directory.Delete(storeRoot, recursive: true);
        }
        GC.SuppressFinalize(this);
    }

    /// <summary>The system clock, moved on by a test to see a link expire.</summary>
    private sealed class MovableTime : TimeProvider
    {
        public TimeSpan Ahead { get; set; }

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Ahead;
    }

    private sealed record Place(Organisation Organisation, Centre Centre, Room Room, Child Maya, Child Leo, Child Aria, AlagaUser Ana, AlagaUser Tunde);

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
            Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@photos.test", Email = $"{Guid.NewGuid():N}@photos.test",
            DisplayName = displayName, CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, room, Child("Maya"), Child("Leo"), Child("Aria"), User("Ana Santos"), User("Tunde Okafor"));
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.Users.AddRange(place.Ana, place.Tunde);
            db.AddRange(organisation, centre, room, place.Maya, place.Leo, place.Aria);
            foreach (var (user, child) in new[] { (place.Ana, place.Maya), (place.Tunde, place.Leo) })
            {
                var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = user.DisplayName, UserId = user.Id, CreatedAtUtc = now };
                db.AddRange(contact, new ChildContact
                {
                    Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = contact.Id,
                    Relationship = "Parent", IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now,
                });
            }
            await db.SaveChangesAsync();
        }

        var educator = Person(place, Role.Educator);
        var attendance = new AttendanceService(new SignedInDatabase(fixture, educator), new CurrentUser { User = educator }, TimeProvider.System);
        foreach (var child in new[] { place.Maya, place.Leo, place.Aria })
        {
            Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(new AttendanceInput(
                Guid.NewGuid(), centre.Id, AttendanceKind.ChildCheckedIn, now.AddMinutes(-10), ChildId: child.Id, RoomId: room.Id))).Outcome);
        }
        return place;
    }

    private static ClaimsPrincipal Person(Place place, Role role, Guid? userId = null)
    {
        var person = SignedInDatabase.Person(place.Organisation.Id, role, role is Role.Owner or Role.Parent ? null : place.Centre.Id);
        if (userId is { } id)
        {
            var identity = (ClaimsIdentity)person.Identity!;
            identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
        }
        return person;
    }

    private PhotoLinks Links() => new(dataProtection, time);

    private ChildrenService ChildrenFor(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, Links(), new FileSystemPhotoStore(storeRoot));

    private FamilyService FamilyFor(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, ChildrenFor(user), Links(), time);

    /// <summary>Four photos, a minute apart: Maya alone, Maya with Leo, Leo alone, Leo with Aria.</summary>
    private async Task<(Guid MayaAlone, Guid MayaAndLeo, Guid LeoAlone, Guid LeoAndAria)> PhotosAsync(Place place)
    {
        var educator = Person(place, Role.Educator);
        var photos = new ClassroomPhotoService(new SignedInDatabase(fixture, educator), new CurrentUser { User = educator }, TimeProvider.System,
            new FileSystemPhotoStore(storeRoot));
        var start = DateTimeOffset.UtcNow.AddMinutes(-5);
        var ids = new List<Guid>();
        foreach (var (children, i) in new[] { new[] { place.Maya }, [place.Maya, place.Leo], [place.Leo], [place.Leo, place.Aria] }.Select((c, i) => (c, i)))
        {
            var upload = new ClassroomPhotoUpload(Guid.NewGuid(), start.AddMinutes(i), place.Room.Id, children.Select(c => c.Id).ToList(), $"Photo {i + 1}", PhonePhoto);
            Assert.Equal(AttendanceOutcome.Stored, (await photos.SaveAsync(place.Centre.Id, upload)).Outcome);
            ids.Add(upload.Id);
        }
        return (ids[0], ids[1], ids[2], ids[3]);
    }

    [Fact]
    public async Task AFamilySeesAPhoto_OnlyWhenItsChildIsInIt_AndEveryChildInItHasConsent()
    {
        var place = await SavedPlaceAsync("Family photos");
        var (mayaAlone, mayaAndLeo, leoAlone, _) = await PhotosAsync(place);
        var ana = FamilyFor(Person(place, Role.Parent, place.Ana.Id));
        var tunde = FamilyFor(Person(place, Role.Parent, place.Tunde.Id));
        var director = ChildrenFor(Person(place, Role.Director));

        // No answer yet: nobody's photos are shared.
        Assert.Empty(await ana.RecentPhotosAsync(place.Maya.Id));
        Assert.Empty(await tunde.RecentPhotosAsync(place.Leo.Id));

        // Maya's family agrees: only the photo of Maya alone, since Leo has no consent yet.
        await director.RecordPhotoConsentAsync(place.Maya.Id, isGiven: true, "Ana Santos");
        Assert.Equal([mayaAlone], (await ana.RecentPhotosAsync(place.Maya.Id)).Select(p => p.Id));
        Assert.Empty(await tunde.RecentPhotosAsync(place.Leo.Id));

        // Leo's too: both families see the photo of both, latest first; the one with Aria (no
        // consent) reaches nobody, and neither family sees the other's child alone.
        await director.RecordPhotoConsentAsync(place.Leo.Id, isGiven: true, "Tunde Okafor");
        var anas = await ana.RecentPhotosAsync(place.Maya.Id);
        Assert.Equal([mayaAndLeo, mayaAlone], anas.Select(p => p.Id));
        Assert.Equal(["Photo 2", "Photo 1"], anas.Select(p => p.Caption));
        Assert.Equal([leoAlone, mayaAndLeo], (await tunde.RecentPhotosAsync(place.Leo.Id)).Select(p => p.Id));

        // A parent asking for another family's child sees nothing.
        Assert.Empty(await ana.RecentPhotosAsync(place.Leo.Id));
        Assert.Empty(await tunde.RecentPhotosAsync(place.Maya.Id));

        // Leo's family changes its mind: the shared photo goes from Maya's family's page too.
        await Task.Delay(10);
        await director.RecordPhotoConsentAsync(place.Leo.Id, isGiven: false, "Tunde Okafor, by phone");
        Assert.Equal([mayaAlone], (await ana.RecentPhotosAsync(place.Maya.Id)).Select(p => p.Id));
        Assert.Empty(await tunde.RecentPhotosAsync(place.Leo.Id));
    }

    [Fact]
    public async Task TheSentReport_HasTheDaysSharedPhotos_InTheOrderTheyWereTaken()
    {
        var place = await SavedPlaceAsync("Family report photos");
        var (mayaAlone, mayaAndLeo, _, _) = await PhotosAsync(place);
        var director = ChildrenFor(Person(place, Role.Director));
        await director.RecordPhotoConsentAsync(place.Maya.Id, isGiven: true, "Ana Santos");
        await director.RecordPhotoConsentAsync(place.Leo.Id, isGiven: true, "Tunde Okafor");
        var ana = FamilyFor(Person(place, Role.Parent, place.Ana.Id));

        var zone = TimeZoneInfo.FindSystemTimeZoneById(place.Centre.TimeZoneId);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow.AddMinutes(-5), zone).DateTime);
        Assert.Null(await ana.ReportAsync(place.Maya.Id, day));
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.ReportSends.Add(new ReportSend
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ChildId = place.Maya.Id,
                Date = day, SentAtUtc = DateTimeOffset.UtcNow, IsScheduled = true,
            });
            await db.SaveChangesAsync();
        }

        var report = await ana.ReportAsync(place.Maya.Id, day);
        Assert.NotNull(report);
        Assert.Empty(report.Entries);
        Assert.Equal([mayaAlone, mayaAndLeo], report.Photos.Select(p => p.Id));
        Assert.Equal(zone.GetUtcOffset(report.Photos[0].TakenAt), report.Photos[0].TakenAt.Offset);
        Assert.Empty((await ana.ReportAsync(place.Maya.Id, day.AddDays(-1)))?.Photos ?? []);
    }

    [Fact]
    public async Task APhotoLink_WorksOnlyForTheParentItWasMadeFor_AndOnlyFor15Minutes()
    {
        var place = await SavedPlaceAsync("Family photo links");
        await PhotosAsync(place);
        await ChildrenFor(Person(place, Role.Director)).RecordPhotoConsentAsync(place.Maya.Id, isGiven: true, "Ana Santos");
        var anaPerson = Person(place, Role.Parent, place.Ana.Id);
        var photo = (await FamilyFor(anaPerson).RecentPhotosAsync(place.Maya.Id)).Single();

        Assert.StartsWith(PhotoLinks.PathPrefix.TrimStart('/'), photo.Url);
        var token = photo.Url![PhotoLinks.PathPrefix.TrimStart('/').Length..];
        var links = Links();
        Assert.Equal(photo.Id, links.ReadFor(token, anaPerson)?.PhotoId);
        Assert.Null(links.ReadFor(token, Person(place, Role.Parent, place.Tunde.Id)));
        Assert.Null(links.ReadFor(token, Person(place, Role.Director)));
        Assert.NotNull(await new FileSystemPhotoStore(storeRoot).ReadAsync(place.Organisation.Id, photo.Id));

        time.Ahead = PhotoLinks.Lifetime + TimeSpan.FromSeconds(1);
        Assert.Null(links.ReadFor(token, anaPerson));
    }

    [Fact]
    public async Task AParentOfAnotherOrganisation_SeesNoneOfThePhotos()
    {
        var place = await SavedPlaceAsync("Family photos mine");
        var other = await SavedPlaceAsync("Family photos theirs");
        await PhotosAsync(place);
        await ChildrenFor(Person(place, Role.Director)).RecordPhotoConsentAsync(place.Maya.Id, isGiven: true, "Ana Santos");

        // Their parent, signed in to their own organisation, asking for this organisation's child.
        var outsider = FamilyFor(Person(other, Role.Parent, other.Ana.Id));
        Assert.Empty(await outsider.RecentPhotosAsync(place.Maya.Id));
        Assert.Empty(await outsider.RecentPhotosAsync(other.Maya.Id));
    }
}
