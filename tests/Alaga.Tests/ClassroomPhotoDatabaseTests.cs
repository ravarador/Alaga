using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.4, task 2: photos from a room, against SQL Server. A photo is kept with the children
/// in it, without its camera data; only children checked in that day can be in it; sending it
/// twice keeps one; removing it takes out its rows and its file; another organisation sees and
/// writes none of it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ClassroomPhotoDatabaseTests(AspireAppFixture fixture) : IDisposable
{
    private static readonly byte[] PhonePhoto = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "phone-photo-turned.jpg"));

    private readonly string storeRoot = Path.Combine(Path.GetTempPath(), $"alaga-photos-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(storeRoot))
        {
            Directory.Delete(storeRoot, recursive: true);
        }
        GC.SuppressFinalize(this);
    }

    private sealed record Place(Organisation Organisation, Centre Centre, Room Room, Child Maya, Child Leo, Child Aria);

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
        var place = new Place(organisation, centre, room, Child("Maya"), Child("Leo"), Child("Aria"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, room, place.Maya, place.Leo, place.Aria);
        await db.SaveChangesAsync();

        var educator = Person(place, Role.Educator);
        var attendance = new AttendanceService(new SignedInDatabase(fixture, educator), new CurrentUser { User = educator }, TimeProvider.System);
        foreach (var child in new[] { place.Maya, place.Leo })
        {
            Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(new AttendanceInput(
                Guid.NewGuid(), centre.Id, AttendanceKind.ChildCheckedIn, DateTimeOffset.UtcNow.AddMinutes(-5), ChildId: child.Id, RoomId: room.Id))).Outcome);
        }
        return place;
    }

    private static ClaimsPrincipal Person(Place place, Role role) =>
        SignedInDatabase.Person(place.Organisation.Id, role, role is Role.Owner or Role.Parent or Role.BillingAdmin ? null : place.Centre.Id);

    private ClassroomPhotoService PhotosFor(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, new FileSystemPhotoStore(storeRoot));

    private static ClassroomPhotoUpload Upload(Place place, byte[] image, params Child[] children) =>
        new(Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(-1), place.Room.Id, children.Select(c => c.Id).ToList(), " Painting ", image);

    [Fact]
    public async Task APhoto_IsKeptWithItsChildren_WithoutCameraData_OnceEvenIfSentTwice_AndIsAudited()
    {
        var place = await SavedPlaceAsync("Photos kept");
        var photos = PhotosFor(Person(place, Role.Educator));
        var upload = Upload(place, PhonePhoto, place.Maya, place.Leo);

        Assert.Equal(AttendanceOutcome.Stored, (await photos.SaveAsync(place.Centre.Id, upload)).Outcome);
        Assert.Equal(AttendanceOutcome.AlreadyStored, (await photos.SaveAsync(place.Centre.Id, upload)).Outcome);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var photo = await db.Photos.Include(p => p.Tags).SingleAsync(p => p.CentreId == place.Centre.Id);
        Assert.Equal((upload.Id, "Painting", place.Room.Id), (photo.Id, photo.Caption, photo.RoomId));
        Assert.Equal(new[] { place.Maya.Id, place.Leo.Id }.Order(), photo.Tags.Select(t => t.ChildId).Order());

        var kept = await new FileSystemPhotoStore(storeRoot).ReadAsync(place.Organisation.Id, photo.Id);
        Assert.NotNull(kept);
        // The phone's EXIF block (orientation, camera, date) isn't kept.
        Assert.DoesNotContain("Exif", System.Text.Encoding.Latin1.GetString(kept));
        using (var codec = SKCodec.Create(new SKMemoryStream(kept)))
        {
            Assert.Equal(SKEncodedImageFormat.Jpeg, codec.EncodedFormat);
            Assert.Equal(SKEncodedOrigin.TopLeft, codec.EncodedOrigin);
            Assert.True(Math.Max(codec.Info.Width, codec.Info.Height) <= PhotoProcessor.ClassroomMaxSide);
        }

        Assert.Equal(1, await db.AuditLog.CountAsync(a => a.EntityType == "Photo" && a.EntityId == photo.Id.ToString()));
        var tagIds = photo.Tags.Select(t => t.Id.ToString()).ToList();
        Assert.Equal(2, await db.AuditLog.CountAsync(a => a.EntityType == "PhotoTag" && tagIds.Contains(a.EntityId)));
    }

    [Fact]
    public async Task APhoto_IsRefused_ForAChildNotCheckedIn_NoChildren_NotAnImage_OrSomeoneWhoCantTakeThem()
    {
        var place = await SavedPlaceAsync("Photos refused");
        var photos = PhotosFor(Person(place, Role.Educator));

        Assert.Equal("Aria isn't checked in today, so can't be in a photo.",
            (await photos.SaveAsync(place.Centre.Id, Upload(place, PhonePhoto, place.Maya, place.Aria))).Reason);
        Assert.Equal("Choose the children in the photo.", (await photos.SaveAsync(place.Centre.Id, Upload(place, PhonePhoto))).Reason);
        Assert.Equal("Choose a JPEG, PNG or WebP photo.",
            (await photos.SaveAsync(place.Centre.Id, Upload(place, "not a photo"u8.ToArray(), place.Maya))).Reason);
        Assert.Equal("You can't add photos at this centre.",
            (await PhotosFor(Person(place, Role.BillingAdmin)).SaveAsync(place.Centre.Id, Upload(place, PhonePhoto, place.Maya))).Reason);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.False(await db.Photos.AnyAsync(p => p.CentreId == place.Centre.Id));
        Assert.False(Directory.Exists(Path.Combine(storeRoot, place.Organisation.Id.ToString())) &&
            Directory.EnumerateFiles(Path.Combine(storeRoot, place.Organisation.Id.ToString())).Any());
    }

    [Fact]
    public async Task RemovingAPhoto_TakesOutItsRowsAndItsFile_AndSaysWhoWasInIt()
    {
        var place = await SavedPlaceAsync("Photos removed");
        var photos = PhotosFor(Person(place, Role.Educator));
        var upload = Upload(place, PhonePhoto, place.Maya, place.Leo);
        await photos.SaveAsync(place.Centre.Id, upload);

        Assert.Equal(AttendanceOutcome.Stored, (await photos.RemoveAsync(place.Centre.Id, upload.Id)).Outcome);
        Assert.Equal(AttendanceOutcome.AlreadyStored, (await photos.RemoveAsync(place.Centre.Id, upload.Id)).Outcome);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.False(await db.Photos.AnyAsync(p => p.Id == upload.Id));
        Assert.False(await db.PhotoTags.AnyAsync(t => t.PhotoId == upload.Id));
        Assert.Null(await new FileSystemPhotoStore(storeRoot).ReadAsync(place.Organisation.Id, upload.Id));
        Assert.Equal(1, await db.AuditLog.CountAsync(a => a.EntityType == "Photo" && a.EntityId == upload.Id.ToString() && a.Action == AuditAction.Deleted));
        Assert.Equal(2, await db.AuditLog.CountAsync(a => a.EntityType == "PhotoTag" && a.Action == AuditAction.Deleted
            && (a.Changes.Contains(place.Maya.Id.ToString()) || a.Changes.Contains(place.Leo.Id.ToString()))));
    }

    [Fact]
    public async Task AnotherOrganisation_SeesAndWritesNoneOfThePhotos()
    {
        var place = await SavedPlaceAsync("Photos mine");
        var other = await SavedPlaceAsync("Photos theirs");
        var upload = Upload(place, PhonePhoto, place.Maya);
        await PhotosFor(Person(place, Role.Educator)).SaveAsync(place.Centre.Id, upload);

        var outsider = PhotosFor(Person(other, Role.Owner));
        // Their owner can't see the centre at all, and removing finds nothing to remove.
        Assert.Equal("Centre not found.", (await outsider.SaveAsync(place.Centre.Id, Upload(place, PhonePhoto, place.Maya))).Reason);
        await outsider.RemoveAsync(place.Centre.Id, upload.Id);
        await using (var mine = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            Assert.Equal(1, await mine.Photos.CountAsync(p => p.CentreId == place.Centre.Id));
            Assert.Equal(1, await mine.PhotoTags.CountAsync(t => t.PhotoId == upload.Id));
        }
        Assert.NotNull(await new FileSystemPhotoStore(storeRoot).ReadAsync(place.Organisation.Id, upload.Id));

        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await theirs.Photos.IgnoreQueryFilters().CountAsync(p => p.Id == upload.Id));
        Assert.Equal(0, await theirs.PhotoTags.IgnoreQueryFilters().CountAsync(t => t.PhotoId == upload.Id));
        theirs.PhotoTags.Add(new PhotoTag { Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, PhotoId = upload.Id, ChildId = place.Leo.Id });
        await Assert.ThrowsAsync<TenantViolationException>(() => theirs.SaveChangesAsync());
    }
}
