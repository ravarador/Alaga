using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Children;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.4, task 1: photo consent against SQL Server. A child starts with no consent; a
/// director records the family's answer; the latest answer stands and every answer is kept; the
/// database refuses to change or delete one; another organisation sees and writes none.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class PhotoConsentDatabaseTests(AspireAppFixture fixture)
{
    private sealed record Place(Organisation Organisation, Centre Centre, Child Maya, AlagaUser Mother);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} centre", CreatedAtUtc = now };
        var maya = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id,
            FirstName = "Maya", LastName = "Santos", DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        var mother = new AlagaUser
        {
            Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@consent.test", Email = $"{Guid.NewGuid():N}@consent.test",
            DisplayName = "Ana Santos", CreatedAtUtc = now,
        };
        var ana = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Ana Santos", UserId = mother.Id, CreatedAtUtc = now };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Users.Add(mother);
        db.AddRange(organisation, centre, maya, ana, new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = maya.Id, ContactId = ana.Id,
            Relationship = "Mother", IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now,
        });
        await db.SaveChangesAsync();
        return new Place(organisation, centre, maya, mother);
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

    private ChildrenService ChildrenFor(ClaimsPrincipal user)
    {
        var links = new PhotoLinks(new EphemeralDataProtectionProvider(), TimeProvider.System);
        return new ChildrenService(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, links,
            new FileSystemPhotoStore(Path.GetTempPath()));
    }

    private FamilyService FamilyFor(ClaimsPrincipal user)
    {
        var links = new PhotoLinks(new EphemeralDataProtectionProvider(), TimeProvider.System);
        return new FamilyService(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, ChildrenFor(user), links, TimeProvider.System);
    }

    private static ChildListRow Row(IReadOnlyList<CentreChildren> list, Guid childId) =>
        list.SelectMany(c => c.Rooms).SelectMany(r => r.Children).Single(c => c.Id == childId);

    [Fact]
    public async Task NoAnswerMeansNoPhotos_TheLatestAnswerStands_AndEveryAnswerIsKept()
    {
        var place = await SavedPlaceAsync("Consent answers");
        var director = ChildrenFor(Person(place, Role.Director));
        var parent = FamilyFor(Person(place, Role.Parent, place.Mother.Id));

        var before = (await director.LoadChildAsync(place.Maya.Id))!;
        Assert.Null(before.PhotoConsent);
        Assert.True(before.NoPhotos);
        Assert.True(Row(await director.LoadListAsync(), place.Maya.Id).NoPhotos);
        Assert.StartsWith("Not recorded yet, so the centre doesn't share photos of Maya", await parent.PhotoConsentTextAsync(place.Maya.Id));

        await director.RecordPhotoConsentAsync(place.Maya.Id, isGiven: true, "  Ana Santos, on the enrolment form ");
        var given = (await director.LoadChildAsync(place.Maya.Id))!;
        Assert.False(given.NoPhotos);
        Assert.Equal((true, "Ana Santos, on the enrolment form"), (given.PhotoConsent!.IsGiven, given.PhotoConsent.GivenBy));
        Assert.False(Row(await director.LoadListAsync(), place.Maya.Id).NoPhotos);
        Assert.Equal("Agreed by Ana Santos, on the enrolment form: photos of Maya may be shared with the families of the children in them.",
            await parent.PhotoConsentTextAsync(place.Maya.Id));

        await Task.Delay(10);
        await director.RecordPhotoConsentAsync(place.Maya.Id, isGiven: false, "Ana Santos, by phone");
        var declined = (await director.LoadChildAsync(place.Maya.Id))!;
        Assert.True(declined.NoPhotos);
        Assert.Equal([false, true], declined.PhotoConsents.Select(a => a.IsGiven));
        Assert.True(Row(await director.LoadListAsync(), place.Maya.Id).NoPhotos);
        Assert.Equal("Declined by Ana Santos, by phone: photos of Maya aren't shared.", await parent.PhotoConsentTextAsync(place.Maya.Id));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var ids = await db.PhotoConsents.Where(c => c.ChildId == place.Maya.Id).Select(c => c.Id.ToString()).ToListAsync();
        Assert.Equal(2, await db.AuditLog.CountAsync(a => a.EntityType == "PhotoConsent" && ids.Contains(a.EntityId)));
    }

    [Fact]
    public async Task OnlyManagersRecordAnAnswer_AndAnAnswerCantBeChangedOrDeleted()
    {
        var place = await SavedPlaceAsync("Consent rules");
        var educator = ChildrenFor(Person(place, Role.Educator));
        var refused = await Assert.ThrowsAsync<ChildrenRefusedException>(() => educator.RecordPhotoConsentAsync(place.Maya.Id, true, "Ana Santos"));
        Assert.Equal("You can't change children's records at that centre.", refused.Message);
        var director = ChildrenFor(Person(place, Role.Director));
        refused = await Assert.ThrowsAsync<ChildrenRefusedException>(() => director.RecordPhotoConsentAsync(place.Maya.Id, true, "  "));
        Assert.Equal("Enter who in the family answered.", refused.Message);

        await director.RecordPhotoConsentAsync(place.Maya.Id, isGiven: true, "Ana Santos");
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var answer = await db.PhotoConsents.SingleAsync(c => c.ChildId == place.Maya.Id);
        answer.IsGiven = false;
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        db.PhotoConsents.Remove(await db.PhotoConsents.SingleAsync(c => c.ChildId == place.Maya.Id));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        await using var check = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.True((await check.PhotoConsents.SingleAsync(c => c.ChildId == place.Maya.Id)).IsGiven);
    }

    [Fact]
    public async Task AnotherOrganisation_SeesAndWritesNoneOfTheAnswers()
    {
        var place = await SavedPlaceAsync("Consent mine");
        var other = await SavedPlaceAsync("Consent theirs");
        await ChildrenFor(Person(place, Role.Director)).RecordPhotoConsentAsync(place.Maya.Id, isGiven: true, "Ana Santos");

        var outsider = ChildrenFor(Person(other, Role.Owner));
        var refused = await Assert.ThrowsAsync<ChildrenRefusedException>(() => outsider.RecordPhotoConsentAsync(place.Maya.Id, false, "Someone"));
        Assert.Equal("That child wasn't found.", refused.Message);
        Assert.Null(await FamilyFor(Person(other, Role.Parent, other.Mother.Id)).PhotoConsentTextAsync(place.Maya.Id));

        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await theirs.PhotoConsents.IgnoreQueryFilters().CountAsync(c => c.ChildId == place.Maya.Id));
        theirs.PhotoConsents.Add(new PhotoConsent
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = place.Maya.Id, IsGiven = false,
            GivenBy = "Someone else", RecordedAtUtc = DateTimeOffset.UtcNow,
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => theirs.SaveChangesAsync());
    }
}
