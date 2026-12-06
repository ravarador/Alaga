using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Observations;
using Alaga.Web.Photos;
using Alaga.Web.Reports;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.1, task 2: observations sent from a classroom tablet, against SQL Server. Grace
/// unlocks the tablet and logs an observation of Maya and Leo with a new photo of them; sending it
/// again stores it once; the photo is tagged with both and in their reports; it is under Grace's
/// name on the centre's day. A photo of a child not checked in is refused, and so is the
/// observation with it; without a photo, that child can be in one. Another organisation's tablet
/// can't log one of these children, or reuse the id.
/// </summary>
[Collection(AspireAppCollection.Name)]
public sealed class TabletObservationDatabaseTests(AspireAppFixture fixture) : IDisposable
{
    private const string Pin = "1357";
    private static readonly IPasswordHasher<StaffMember> Hasher = new PasswordHasher<StaffMember>();
    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
    private static readonly byte[] PhonePhoto = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "phone-photo-turned.jpg"));

    private readonly string storeRoot = Path.Combine(Path.GetTempPath(), $"alaga-photos-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(storeRoot))
        {
            Directory.Delete(storeRoot, recursive: true);
        }
    }

    private sealed record Place(Organisation Organisation, Centre Centre, Room Room, Child Maya, Child Leo, Child Zoe, StaffMember Grace);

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
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        var grace = new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = "Grace Mensah",
            Kind = StaffKind.Employee, CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, room, Child("Maya", "Santos"), Child("Leo", "Okafor"), Child("Zoe", "Park"), grace);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, room, place.Maya, place.Leo, place.Zoe, grace);
        await db.SaveChangesAsync();
        return place;
    }

    /// <summary>A director registers a tablet at the centre and sets Grace's PIN; Grace unlocks it.</summary>
    private async Task<ClaimsPrincipal> UnlockedTabletAsync(Place place)
    {
        var director = SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Test director");
        var tablets = await TabletsForAsync(director);
        var credential = await tablets.RegisterAsync(place.Centre.Id, "Busy Bees tablet");
        await tablets.SetPinAsync(place.Grace.Id, Pin);
        var tablet = (await tablets.IdentifyAsync(credential))!;
        var unlocked = await tablets.UnlockAsync(tablet, place.Grace.Id, Pin);
        Assert.True(unlocked.Succeeded);
        return unlocked.Principal!;
    }

    private async Task<TabletService> TabletsForAsync(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, Hasher, TimeProvider.System);

    /// <summary>The tablet's store, with Maya and Leo checked in; Zoe isn't.</summary>
    private async Task<ServerClassroomStore> TabletStoreAsync(Place place)
    {
        var tablet = await UnlockedTabletAsync(place);
        var database = new SignedInDatabase(fixture, tablet);
        var currentUser = new CurrentUser { User = tablet };
        var photos = new ClassroomPhotoService(database, currentUser, TimeProvider.System, new FileSystemPhotoStore(storeRoot));
        var store = new ServerClassroomStore(
            database, currentUser, new AttendanceService(database, currentUser, TimeProvider.System), await TabletsForAsync(tablet),
            photos: Links, reports: new ReportService(database, currentUser, TimeProvider.System), classroomPhotos: photos,
            observations: new ObservationService(database, currentUser, TimeProvider.System, Links));
        foreach (var child in new[] { place.Maya, place.Leo })
        {
            var checkIn = await store.SaveAsync(new ClassroomEntry(
                Guid.NewGuid(), AttendanceKind.ChildCheckedIn, DateTimeOffset.UtcNow.AddMinutes(-30), ChildId: child.Id, RoomId: place.Room.Id));
            Assert.True(checkIn.Saved, checkIn.Reason);
        }
        return store;
    }

    private static ClassroomObservation Ramp(Place place, ClassroomPhotoUpload? photo, params Child[] children) => new(
        Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(-1), place.Room.Id, children.Select(c => c.Id).ToList(),
        "  Built a ramp together and rolled the cars down it. ", LearningFoundation.Belonging | LearningFoundation.Engagement,
        SharedWithFamily: true, photo);

    private static ClassroomPhotoUpload Photo(params Child[] children) =>
        new(Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(-1), null, children.Select(c => c.Id).ToList(), null, PhonePhoto);

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Toronto).DateTime);

    [Fact]
    public async Task GraceLogsAnObservationWithANewPhoto_OnceHoweverOftenItIsSent()
    {
        var place = await SavedPlaceAsync("Tablet observe");
        var store = await TabletStoreAsync(place);

        // The tablet tagged only Maya; the photo is of everyone in the observation.
        var ramp = Ramp(place, Photo(place.Maya), place.Maya, place.Leo);
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveObservationAsync(ramp));
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveObservationAsync(ramp));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var stored = await db.Observations.AsNoTracking().Include(o => o.Children).SingleAsync(o => o.CentreId == place.Centre.Id);
        Assert.Equal(ramp.Id, stored.Id);
        Assert.Equal((Today, "Built a ramp together and rolled the cars down it.", LearningFoundation.Belonging | LearningFoundation.Engagement, true, "Grace Mensah"),
            (stored.ObservedOn, stored.Text, stored.Foundations, stored.SharedWithFamily, stored.RecordedByName));
        Assert.Equal(new[] { place.Maya.Id, place.Leo.Id }.Order(), stored.Children.Select(c => c.ChildId).Order());
        Assert.Equal(ramp.Photo!.Id, stored.PhotoId);
        var photo = await db.Photos.AsNoTracking().Include(p => p.Tags).SingleAsync(p => p.Id == ramp.Photo.Id);
        Assert.Equal(new[] { place.Maya.Id, place.Leo.Id }.Order(), photo.Tags.Select(t => t.ChildId).Order());
        Assert.Equal(place.Room.Id, photo.RoomId);
        Assert.Equal(1, await db.Photos.CountAsync(p => p.CentreId == place.Centre.Id));

        // The photo is in the day the tablet loads, for both children.
        var day = await store.LoadDayAsync();
        var dayPhoto = Assert.Single(day.Photos);
        Assert.Equal(new[] { place.Maya.Id, place.Leo.Id }.Order(), dayPhoto.ChildIds.Order());

        // And the office sees it on Leo's page, with Maya.
        var director = SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id, "Test director");
        var office = new ObservationService(new SignedInDatabase(fixture, director), new CurrentUser { User = director }, TimeProvider.System, Links);
        var leo = Assert.Single((await office.ForChildAsync(place.Leo.Id))!.Observations);
        Assert.Equal(["Maya Santos"], leo.OtherChildren);
        Assert.NotNull(leo.PhotoUrl);

        // Logged under Grace on the tablet.
        var audit = await db.AuditLog.AsNoTracking().SingleAsync(e => e.EntityType == "Observation" && e.EntityId == ramp.Id.ToString());
        Assert.Equal("Grace Mensah on tablet Busy Bees tablet", audit.ActorName);
    }

    [Fact]
    public async Task APhotoOfAChildNotCheckedIn_IsRefused_AndSoIsItsObservation()
    {
        var place = await SavedPlaceAsync("Tablet observe photo");
        var store = await TabletStoreAsync(place);

        var withZoe = Ramp(place, Photo(place.Maya, place.Zoe), place.Maya, place.Zoe);
        Assert.Equal(ClassroomSaveResult.Refuse("Zoe isn't checked in today, so can't be in a photo."), await store.SaveObservationAsync(withZoe));
        Assert.Equal(ClassroomSaveResult.Refuse("Write what you saw. Choose at least one foundation it shows."),
            await store.SaveObservationAsync(Ramp(place, null, place.Maya) with { Text = " ", Foundations = LearningFoundation.None }));
        Assert.Equal(ClassroomSaveResult.Refuse("The observation's time is later than now. Check the device's clock."),
            await store.SaveObservationAsync(Ramp(place, null, place.Maya) with { ObservedAtUtc = DateTimeOffset.UtcNow.AddHours(1) }));
        Assert.Equal(ClassroomSaveResult.Refuse("Choose the children you saw."), await store.SaveObservationAsync(Ramp(place, null)));

        // Without the photo, Zoe can be in it.
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveObservationAsync(withZoe with { Photo = null }));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal([withZoe.Id], await db.Observations.Where(o => o.CentreId == place.Centre.Id).Select(o => o.Id).ToListAsync());
        Assert.Null((await db.Observations.SingleAsync(o => o.Id == withZoe.Id)).PhotoId);
        Assert.Equal(0, await db.Photos.CountAsync(p => p.CentreId == place.Centre.Id));
    }

    [Fact]
    public async Task AnotherOrganisationsTablet_CantLogTheseChildren_OrReuseTheId()
    {
        var place = await SavedPlaceAsync("Tablet observe ours");
        var other = await SavedPlaceAsync("Tablet observe theirs");
        var ours = await TabletStoreAsync(place);
        var theirs = await TabletStoreAsync(other);

        var ramp = Ramp(place, null, place.Maya);
        Assert.Equal(ClassroomSaveResult.Ok, await ours.SaveObservationAsync(ramp));
        Assert.Equal(ClassroomSaveResult.Refuse("A child in the observation isn't at this centre."),
            await theirs.SaveObservationAsync(Ramp(other, null, place.Maya)));
        Assert.Equal(ClassroomSaveResult.Refuse("Another observation was already stored with this id."),
            await theirs.SaveObservationAsync(ramp with { ChildIds = [other.Maya.Id] }));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await db.Observations.CountAsync());
        Assert.Equal(0, await db.ObservationChildren.CountAsync(l => l.ChildId == place.Maya.Id));
    }
}
