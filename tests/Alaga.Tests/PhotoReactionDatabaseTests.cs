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
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.4, task 4: likes and comments on photos, against SQL Server. A guardian likes or
/// comments on a shared photo of their child; their child's other guardians see it; another family
/// in the same photo doesn't; nobody reacts to a photo they can't see; removing the photo takes
/// its likes and comments out, in the audit log; another organisation sees and writes none.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class PhotoReactionDatabaseTests(AspireAppFixture fixture) : IDisposable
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
        GC.SuppressFinalize(this);
    }

    private sealed record Place(
        Organisation Organisation, Centre Centre, Room Room, Child Maya, Child Leo, AlagaUser Ana, AlagaUser Carlos, AlagaUser Tunde);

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
        AlagaUser User(string displayName) => new()
        {
            Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@reactions.test", Email = $"{Guid.NewGuid():N}@reactions.test",
            DisplayName = displayName, CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, room, Child("Maya", "Santos"), Child("Leo", "Okafor"),
            User("Ana Santos"), User("Carlos Santos"), User("Tunde Okafor"));
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.Users.AddRange(place.Ana, place.Carlos, place.Tunde);
            db.AddRange(organisation, centre, room, place.Maya, place.Leo);
            foreach (var (user, child) in new[] { (place.Ana, place.Maya), (place.Carlos, place.Maya), (place.Tunde, place.Leo) })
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
        foreach (var child in new[] { place.Maya, place.Leo })
        {
            Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(new AttendanceInput(
                Guid.NewGuid(), centre.Id, AttendanceKind.ChildCheckedIn, RecentTimes.MinutesAgo(10, now), ChildId: child.Id, RoomId: room.Id))).Outcome);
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

    private ChildrenService ChildrenFor(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, links, new FileSystemPhotoStore(storeRoot));

    private FamilyService FamilyFor(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, ChildrenFor(user), links, TimeProvider.System);

    private FamilyService Parent(Place place, AlagaUser user) => FamilyFor(Person(place, Role.Parent, user.Id));

    private ClassroomPhotoService PhotosFor(Place place)
    {
        var educator = Person(place, Role.Educator);
        return new ClassroomPhotoService(new SignedInDatabase(fixture, educator), new CurrentUser { User = educator }, TimeProvider.System,
            new FileSystemPhotoStore(storeRoot));
    }

    private async Task<Guid> PhotoAsync(Place place, params Child[] children)
    {
        var upload = new ClassroomPhotoUpload(Guid.NewGuid(), RecentTimes.MinutesAgo(1), place.Room.Id, children.Select(c => c.Id).ToList(), "Painting", PhonePhoto);
        Assert.Equal(AttendanceOutcome.Stored, (await PhotosFor(place).SaveAsync(place.Centre.Id, upload)).Outcome);
        return upload.Id;
    }

    private async Task ConsentAsync(Place place, params Child[] children)
    {
        foreach (var child in children)
        {
            await ChildrenFor(Person(place, Role.Director)).RecordPhotoConsentAsync(child.Id, isGiven: true, "A guardian");
        }
    }

    [Fact]
    public async Task ALikeAndAComment_AreSeenByTheChildsGuardians_NotByAnotherFamilyInThePhoto()
    {
        var place = await SavedPlaceAsync("Reactions seen");
        await ConsentAsync(place, place.Maya, place.Leo);
        var photoId = await PhotoAsync(place, place.Maya, place.Leo);
        var ana = Parent(place, place.Ana);

        Assert.Null(await ana.LikeAsync(place.Maya.Id, photoId, like: true));
        Assert.Null(await ana.LikeAsync(place.Maya.Id, photoId, like: true));
        Assert.Null(await ana.CommentAsync(place.Maya.Id, photoId, "  Love the colours! "));

        var anas = Assert.Single(await ana.RecentPhotosAsync(place.Maya.Id));
        Assert.True(anas.LikedByMe);
        Assert.Equal(["You"], anas.LikedBy);
        var comment = Assert.Single(anas.Comments!);
        Assert.Equal(("Ana Santos", "Love the colours!", true), (comment.Name, comment.Text, comment.IsMine));

        // Maya's other guardian sees Ana's like and comment.
        var carlos = Assert.Single(await Parent(place, place.Carlos).RecentPhotosAsync(place.Maya.Id));
        Assert.False(carlos.LikedByMe);
        Assert.Equal(["Ana Santos"], carlos.LikedBy);
        Assert.Equal([("Ana Santos", false)], carlos.Comments!.Select(c => (c.Name, c.IsMine)));

        // Leo's family sees the same photo, but none of that; their own comment stays theirs.
        var tunde = Parent(place, place.Tunde);
        var tundes = Assert.Single(await tunde.RecentPhotosAsync(place.Leo.Id));
        Assert.Empty(tundes.LikedBy!);
        Assert.Empty(tundes.Comments!);
        Assert.Null(await tunde.CommentAsync(place.Leo.Id, photoId, "Great day"));
        Assert.Equal(["Great day"], (await tunde.RecentPhotosAsync(place.Leo.Id)).Single().Comments!.Select(c => c.Text));
        Assert.Equal(["Love the colours!"], (await ana.RecentPhotosAsync(place.Maya.Id)).Single().Comments!.Select(c => c.Text));

        // Ana takes her like back; one like was ever kept, and each change is in the audit log.
        Assert.Null(await ana.LikeAsync(place.Maya.Id, photoId, like: false));
        Assert.Empty((await ana.RecentPhotosAsync(place.Maya.Id)).Single().LikedBy!);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal(0, await db.PhotoLikes.CountAsync(l => l.PhotoId == photoId));
        Assert.Equal(2, await db.PhotoComments.CountAsync(c => c.PhotoId == photoId));
        Assert.Equal([AuditAction.Added, AuditAction.Deleted],
            await db.AuditLog.Where(a => a.EntityType == "PhotoLike" && a.Changes.Contains(photoId.ToString())).OrderBy(a => a.Id).Select(a => a.Action).ToListAsync());
        Assert.Equal(2, await db.AuditLog.CountAsync(a => a.EntityType == "PhotoComment" && a.Changes.Contains(photoId.ToString())));
    }

    [Fact]
    public async Task NobodyReacts_ToAPhotoTheyCantSee_OrWithAnEmptyOrLongComment()
    {
        var place = await SavedPlaceAsync("Reactions refused");
        await ConsentAsync(place, place.Maya);
        var withLeo = await PhotoAsync(place, place.Maya, place.Leo);
        var leoAlone = await PhotoAsync(place, place.Leo);
        var mayaAlone = await PhotoAsync(place, place.Maya);
        var ana = Parent(place, place.Ana);

        // Leo has no consent, so the group photo isn't shared; and the photo of Leo alone isn't of Maya.
        Assert.Equal("That photo isn't one you can see.", await ana.LikeAsync(place.Maya.Id, withLeo, like: true));
        Assert.Equal("That photo isn't one you can see.", await ana.CommentAsync(place.Maya.Id, leoAlone, "Hi"));
        Assert.Equal("That photo isn't one you can see.", await ana.CommentAsync(place.Leo.Id, leoAlone, "Hi"));
        // Staff don't react from the family pages.
        Assert.Equal("That photo isn't one you can see.", await FamilyFor(Person(place, Role.Director)).LikeAsync(place.Maya.Id, mayaAlone, like: true));

        Assert.Equal("Write a comment first.", await ana.CommentAsync(place.Maya.Id, mayaAlone, "   "));
        Assert.Equal($"The comment is too long. Keep it under {PhotoComment.MaxTextLength} characters.",
            await ana.CommentAsync(place.Maya.Id, mayaAlone, new string('a', PhotoComment.MaxTextLength + 1)));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.False(await db.PhotoLikes.AnyAsync(l => l.OrganisationId == place.Organisation.Id));
        Assert.False(await db.PhotoComments.AnyAsync(c => c.OrganisationId == place.Organisation.Id));
    }

    [Fact]
    public async Task RemovingAPhoto_TakesOutItsLikesAndComments_InTheAuditLog()
    {
        var place = await SavedPlaceAsync("Reactions removed");
        await ConsentAsync(place, place.Maya);
        var photoId = await PhotoAsync(place, place.Maya);
        var ana = Parent(place, place.Ana);
        await ana.LikeAsync(place.Maya.Id, photoId, like: true);
        await ana.CommentAsync(place.Maya.Id, photoId, "Sweet");

        Assert.Equal(AttendanceOutcome.Stored, (await PhotosFor(place).RemoveAsync(place.Centre.Id, photoId)).Outcome);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.False(await db.PhotoLikes.AnyAsync(l => l.PhotoId == photoId));
        Assert.False(await db.PhotoComments.AnyAsync(c => c.PhotoId == photoId));
        Assert.Equal(1, await db.AuditLog.CountAsync(a => a.EntityType == "PhotoLike" && a.Action == AuditAction.Deleted && a.Changes.Contains(photoId.ToString())));
        Assert.Equal(1, await db.AuditLog.CountAsync(a => a.EntityType == "PhotoComment" && a.Action == AuditAction.Deleted && a.Changes.Contains("Sweet")));
    }

    [Fact]
    public async Task AnotherOrganisation_SeesAndWritesNoneOfTheLikesOrComments()
    {
        var place = await SavedPlaceAsync("Reactions mine");
        var other = await SavedPlaceAsync("Reactions theirs");
        await ConsentAsync(place, place.Maya);
        var photoId = await PhotoAsync(place, place.Maya);
        var ana = Parent(place, place.Ana);
        await ana.LikeAsync(place.Maya.Id, photoId, like: true);
        await ana.CommentAsync(place.Maya.Id, photoId, "Ours");

        // Their parent, signed in to their own organisation, can't react to this organisation's photo.
        Assert.Equal("That photo isn't one you can see.", await Parent(other, other.Ana).CommentAsync(place.Maya.Id, photoId, "Theirs"));

        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await theirs.PhotoLikes.IgnoreQueryFilters().CountAsync(l => l.PhotoId == photoId));
        Assert.Equal(0, await theirs.PhotoComments.IgnoreQueryFilters().CountAsync(c => c.PhotoId == photoId));
        theirs.PhotoComments.Add(new PhotoComment
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, PhotoId = photoId, ChildId = place.Maya.Id,
            UserId = other.Ana.Id, Name = "Outsider", Text = "Hello", CommentedAtUtc = DateTimeOffset.UtcNow,
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => theirs.SaveChangesAsync());
    }
}
