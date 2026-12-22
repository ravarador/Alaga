using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Observations;
using Alaga.Web.Photos;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.1, task 1: observations against SQL Server. An educator logs one of two children with
/// a photo of them and the foundations it shows; it is on both children's pages; sharing it is
/// audited; a photo of other children is refused, and a removed photo leaves the observation
/// without one; a parent, and another organisation, can neither see nor log one.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ObservationDatabaseTests(AspireAppFixture fixture)
{
    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    private sealed record Place(Organisation Organisation, Centre Centre, Child Ava, Child Ben, Child Cal, Guid AvaPhoto, Guid CalPhoto);

    /// <summary>A room with Ava, Ben and Cal; a photo of Ava and Ben from yesterday, and one of Cal alone.</summary>
    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var room = new Room { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees", AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now };
        Child NewChild(string first) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id, FirstName = first, LastName = "Test",
            DateOfBirth = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(-24), CreatedAtUtc = now,
        };
        var (ava, ben, cal) = (NewChild("Ava"), NewChild("Ben"), NewChild("Cal"));
        Photo NewPhoto(params Child[] children)
        {
            var photo = new Photo { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id, TakenAtUtc = now.AddDays(-1), ReceivedAtUtc = now };
            photo.Tags.AddRange(children.Select(c => new PhotoTag { Id = Guid.NewGuid(), OrganisationId = organisation.Id, PhotoId = photo.Id, ChildId = c.Id }));
            return photo;
        }
        var (both, calOnly) = (NewPhoto(ava, ben), NewPhoto(cal));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, room, ava, ben, cal, both, calOnly);
        await db.SaveChangesAsync();
        return new Place(organisation, centre, ava, ben, cal, both.Id, calOnly.Id);
    }

    private ObservationService Observations(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, Links);

    private static ClaimsPrincipal Educator(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id, "Eve Educator");

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);

    [Fact]
    public async Task AnEducator_LogsAnObservationOfTwoChildren_WithTheirPhoto()
    {
        var place = await SavedPlaceAsync("Observe log");
        var educator = Observations(Educator(place));

        var form = await educator.ForChildAsync(place.Ava.Id);
        Assert.Equal(["Ben Test", "Cal Test"], form!.Classmates.Select(c => c.Name));
        Assert.Equal([place.AvaPhoto], form.Photos.Select(p => p.Id));
        Assert.All(form.Photos, p => Assert.NotNull(p.Url));
        Assert.Empty(form.Observations);

        Assert.Equal(["Choose a photo of the children in the observation."],
            await educator.AddAsync(new ObservationInput([place.Ava.Id, place.Ben.Id], Today, "Shared the shovel", LearningFoundation.Belonging, place.CalPhoto, false)));
        Assert.Equal(["Write what you saw.", "Choose at least one foundation it shows."],
            await educator.AddAsync(new ObservationInput([place.Ava.Id], Today, "", LearningFoundation.None, null, false)));
        Assert.Empty(await educator.AddAsync(new ObservationInput(
            [place.Ava.Id, place.Ben.Id], Today.AddDays(-1), " Took turns with the shovel and filled the bucket together. ",
            LearningFoundation.Belonging | LearningFoundation.Engagement, place.AvaPhoto, false)));

        var ava = Assert.Single((await educator.ForChildAsync(place.Ava.Id))!.Observations);
        Assert.Equal((Today.AddDays(-1), "Took turns with the shovel and filled the bucket together.", LearningFoundation.Belonging | LearningFoundation.Engagement, false, "Eve Educator"),
            (ava.ObservedOn, ava.Text, ava.Foundations, ava.SharedWithFamily, ava.RecordedByName));
        Assert.Equal(["Ben Test"], ava.OtherChildren);
        Assert.NotNull(ava.PhotoUrl);
        Assert.Equal(["Ava Test"], Assert.Single((await educator.ForChildAsync(place.Ben.Id))!.Observations).OtherChildren);
        Assert.Empty((await educator.ForChildAsync(place.Cal.Id))!.Observations);

        Assert.True(await educator.SetSharedAsync(ava.Id, shared: true));
        Assert.True(Assert.Single((await educator.ForChildAsync(place.Ava.Id))!.Observations).SharedWithFamily);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var entries = await db.AuditLog.Where(e => e.EntityType == "Observation" && e.EntityId == ava.Id.ToString()).OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(
            [("Observation logged", "Foundations: Belonging, Engagement"), ("Observation shared with the family", "")],
            entries.Select(e => AuditWords.Describe(e.EntityType, e.Action, e.Changes, null)).Select(d => (d.Summary, string.Join("; ", d.Details))).ToList());
        Assert.All(entries, e => Assert.Equal("Eve Educator", e.ActorName));
        Assert.Equal(2, await db.AuditLog.CountAsync(e => e.EntityType == "ObservationChild" && e.Changes.Contains(ava.Id.ToString())));

        // The photo is removed: the observation stays, without it.
        await using (var system = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            system.Photos.Remove(await system.Photos.SingleAsync(p => p.Id == place.AvaPhoto));
            await system.SaveChangesAsync();
        }
        Assert.Null(Assert.Single((await educator.ForChildAsync(place.Ava.Id))!.Observations).PhotoUrl);
        // The database refuses a tag that is on no province's list. Whether one is needed at all is
        // the province's rule, checked above for Ontario.
        db.Observations.Add(new Observation
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ObservedOn = Today, Text = "Text",
            Foundations = (LearningFoundation)128, RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Test",
        });
        var refused = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_Observations_Foundations", refused.InnerException?.Message);
    }

    [Fact]
    public async Task AParent_AndAnotherOrganisation_CanNeitherSeeNorLogOne()
    {
        var place = await SavedPlaceAsync("Observe guarded");
        var other = await SavedPlaceAsync("Observe elsewhere");
        Assert.Empty(await Observations(Educator(place)).AddAsync(new ObservationInput([place.Ava.Id], Today, "Sang a song", LearningFoundation.Expression, null, true)));
        var id = Assert.Single((await Observations(Educator(place)).ForChildAsync(place.Ava.Id))!.Observations).Id;

        foreach (var outsider in new[] { SignedInDatabase.Person(place.Organisation.Id, Role.Parent, place.Centre.Id), Educator(other), SignedInDatabase.Person(other.Organisation.Id, Role.Director, null) })
        {
            var service = Observations(outsider);
            Assert.Null(await service.ForChildAsync(place.Ava.Id));
            Assert.Equal([ObservationService.NotFound], await service.AddAsync(new ObservationInput([place.Ava.Id], Today, "Text", LearningFoundation.Expression, null, false)));
            Assert.False(await service.SetSharedAsync(id, shared: false));
        }
        // Children of two centres can't share an observation.
        Assert.Equal([ObservationService.NotFound],
            await Observations(SignedInDatabase.Person(place.Organisation.Id, Role.Owner, null)).AddAsync(new ObservationInput([place.Ava.Id, other.Ava.Id], Today, "Text", LearningFoundation.Expression, null, false)));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await db.Observations.CountAsync(o => o.Id == id));
        Assert.Equal(0, await db.ObservationChildren.CountAsync(l => l.ChildId == place.Ava.Id));
        db.Observations.Add(new Observation
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ObservedOn = Today, Text = "Outsider",
            Foundations = LearningFoundation.Belonging, RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }
}
