using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Identity;
using Alaga.Web.Observations;
using Alaga.Web.Photos;
using Microsoft.AspNetCore.DataProtection;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.1, task 4: a room's evidence report against SQL Server. This month's observations of
/// the room's children are counted by foundation, with the children who have none; a child who
/// starts next month isn't in it; an earlier month is counted on its own. An educator of another
/// centre, a parent and another organisation can't open it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class RoomEvidenceDatabaseTests(AspireAppFixture fixture)
{
    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    private sealed record Place(Organisation Organisation, Centre Centre, Centre West, Room Room, Room Other, Child Ava, Child Ben, Child Cal, Child Dan, Child Eve);

    /// <summary>
    /// Busy Bees with Ava, Ben, Cal and Dan (who starts next month); Eve is in another room. A
    /// second centre has no rooms.
    /// </summary>
    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now };
        Room NewRoom(string roomName) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = roomName, AgeGroup = AgeGroup.Toddler,
            LicensedCapacity = 15, CreatedAtUtc = now,
        };
        var (room, other) = (NewRoom("Busy Bees"), NewRoom("Little Explorers"));
        Child NewChild(string first, Room childRoom, DateOnly? start = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = childRoom.Id, FirstName = first, LastName = "Test",
            DateOfBirth = Today.AddMonths(-24), StartDate = start, CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, west, room, other,
            NewChild("Ava", room), NewChild("Ben", room), NewChild("Cal", room), NewChild("Dan", room, ThisMonth.AddMonths(1)), NewChild("Eve", other));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west, room, other, place.Ava, place.Ben, place.Cal, place.Dan, place.Eve);
        await db.SaveChangesAsync();
        return place;
    }

    private ObservationService Observations(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, Links);

    private static ClaimsPrincipal Educator(Place place, Guid? centreId = null) =>
        SignedInDatabase.Person(place.Organisation.Id, Role.Educator, centreId ?? place.Centre.Id, "Eve Educator");

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);

    private static DateOnly ThisMonth => new(Today.Year, Today.Month, 1);

    [Fact]
    public async Task ThisMonth_CountsEachFoundation_AndNamesTheChildrenWithNone()
    {
        var place = await SavedPlaceAsync("Evidence count");
        var educator = Observations(Educator(place));
        // This month: Ava and Ben together, Ava alone; Eve in the other room. Last month: Cal.
        Assert.Empty(await educator.AddAsync(new ObservationInput([place.Ava.Id, place.Ben.Id], Today, "Built a ramp.", LearningFoundation.Belonging | LearningFoundation.Engagement, null, false)));
        Assert.Empty(await educator.AddAsync(new ObservationInput([place.Ava.Id], ThisMonth, "Sang a song.", LearningFoundation.Expression, null, true)));
        Assert.Empty(await educator.AddAsync(new ObservationInput([place.Eve.Id], Today, "Climbed.", LearningFoundation.WellBeing, null, false)));
        Assert.Empty(await educator.AddAsync(new ObservationInput([place.Cal.Id], ThisMonth.AddDays(-1), "Counted.", LearningFoundation.Engagement, null, false)));

        Assert.Equal([$"{place.Centre.Name} Busy Bees", $"{place.Centre.Name} Little Explorers"],
            (await educator.EvidenceRoomsAsync()).Select(r => $"{r.CentreName} {r.Name}"));

        var report = await educator.EvidenceAsync(place.Room.Id, month: null);
        Assert.NotNull(report);
        Assert.Equal((ThisMonth, Today, 2), (report.Month, report.Today, report.Total));
        Assert.Equal(["Belonging 1", "Well-being 0", "Engagement 1", "Expression 1"], report.Foundations.Select(f => $"{f.Name} {f.Observations}"));
        // Dan starts next month, so isn't counted yet.
        Assert.Equal(["Ava Test 2", "Ben Test 1", "Cal Test 0"], report.Children.Select(c => $"{c.Name} {c.Observations}"));
        Assert.Equal(["Cal Test"], report.WithNone.Select(c => c.Name));

        var lastMonth = await educator.EvidenceAsync(place.Room.Id, ThisMonth.AddDays(-1));
        Assert.Equal((ThisMonth.AddMonths(-1), 1), (lastMonth!.Month, lastMonth.Total));
        Assert.Equal(["Ava Test", "Ben Test"], lastMonth.WithNone.Select(c => c.Name));
        Assert.Contains("Dan Test", (await educator.EvidenceAsync(place.Room.Id, ThisMonth.AddMonths(1)))!.Children.Select(c => c.Name));
    }

    [Fact]
    public async Task AnotherCentresEducator_AParent_AndAnotherOrganisation_CantOpenIt()
    {
        var place = await SavedPlaceAsync("Evidence guarded");
        var other = await SavedPlaceAsync("Evidence elsewhere");
        foreach (var outsider in new[]
        {
            Educator(place, place.West.Id), SignedInDatabase.Person(place.Organisation.Id, Role.Parent, null),
            SignedInDatabase.Person(other.Organisation.Id, Role.Owner, null),
        })
        {
            var service = Observations(outsider);
            Assert.Null(await service.EvidenceAsync(place.Room.Id, month: null));
            Assert.DoesNotContain(place.Room.Id, (await service.EvidenceRoomsAsync()).Select(r => r.Id));
        }
        Assert.NotNull(await Observations(SignedInDatabase.Person(place.Organisation.Id, Role.Owner, null)).EvidenceAsync(place.Room.Id, month: null));
    }
}
