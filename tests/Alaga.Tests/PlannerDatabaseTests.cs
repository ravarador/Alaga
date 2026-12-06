using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Planner;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.2, task 1: the weekly planner against SQL Server. An educator plans activities for
/// next week in their room, in the order planned, and takes one off; both are in the audit log. A
/// day that has passed is refused. An educator of another centre, a parent and another
/// organisation can neither see, plan nor take off; the database refuses another organisation's row.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class PlannerDatabaseTests(AspireAppFixture fixture)
{
    private sealed record Place(Organisation Organisation, Centre Centre, Centre West, Room Room);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now };
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees", AgeGroup = AgeGroup.Toddler,
            LicensedCapacity = 15, CreatedAtUtc = now,
        };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west, room);
        await db.SaveChangesAsync();
        return new Place(organisation, centre, west, room);
    }

    private PlannerService Planner(ClaimsPrincipal user) => new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System);

    private static ClaimsPrincipal Educator(Place place, Guid? centreId = null) =>
        SignedInDatabase.Person(place.Organisation.Id, Role.Educator, centreId ?? place.Centre.Id, "Eve Educator");

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);

    private static DateOnly NextMonday => PlannerRules.MondayOf(Today).AddDays(7);

    [Fact]
    public async Task AnEducator_PlansNextWeek_AndTakesAnActivityOff()
    {
        var place = await SavedPlaceAsync("Planner plan");
        var educator = Planner(Educator(place));
        Assert.Equal(["Busy Bees"], (await educator.RoomsAsync()).Select(r => r.Name));

        var empty = await educator.WeekAsync(place.Room.Id, day: null);
        Assert.NotNull(empty);
        Assert.Equal((NextMonday, Today), (empty.Monday, empty.Today));
        Assert.Equal(Enumerable.Range(0, 5).Select(i => NextMonday.AddDays(i)), empty.Days.Select(d => d.Day));
        Assert.All(empty.Days, d => Assert.Empty(d.Activities));

        Assert.Empty(await educator.AddAsync(place.Room.Id, new PlannedActivityInput(NextMonday, " Leaf rubbings ", " With crayons on the patio ", LearningFoundation.Engagement | LearningFoundation.Expression)));
        Assert.Empty(await educator.AddAsync(place.Room.Id, new PlannedActivityInput(NextMonday, "Music circle", null, LearningFoundation.None)));
        Assert.Empty(await educator.AddAsync(place.Room.Id, new PlannedActivityInput(NextMonday.AddDays(2), "Water table", "", LearningFoundation.WellBeing)));
        Assert.Equal(["That day has passed: plan from today on."],
            await educator.AddAsync(place.Room.Id, new PlannedActivityInput(Today.AddDays(-1), "Too late", null, LearningFoundation.None)));

        var week = (await educator.WeekAsync(place.Room.Id, NextMonday.AddDays(3)))!;
        Assert.Equal(NextMonday, week.Monday);
        var monday = week.Days[0].Activities;
        Assert.Equal(["Leaf rubbings", "Music circle"], monday.Select(a => a.Title));
        Assert.Equal(("With crayons on the patio", LearningFoundation.Engagement | LearningFoundation.Expression, "Eve Educator"),
            (monday[0].Description, monday[0].Foundations, monday[0].PlannedByName));
        Assert.Null(week.Days[2].Activities.Single().Description);
        Assert.Empty((await educator.WeekAsync(place.Room.Id, NextMonday.AddDays(7)))!.Days.SelectMany(d => d.Activities));

        Assert.True(await educator.RemoveAsync(monday[1].Id));
        Assert.Equal(["Leaf rubbings"], (await educator.WeekAsync(place.Room.Id, NextMonday))!.Days[0].Activities.Select(a => a.Title));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var entries = await db.AuditLog.Where(e => e.EntityType == "PlannedActivity" && e.EntityId == monday[1].Id.ToString()).OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(["Activity planned: Music circle", "Activity taken off the plan: Music circle"],
            entries.Select(e => AuditWords.Describe(e.EntityType, e.Action, e.Changes, null).Summary));
        Assert.All(entries, e => Assert.Equal("Eve Educator", e.ActorName));
    }

    [Fact]
    public async Task AnotherCentresEducator_AParent_AndAnotherOrganisation_CanNeitherSeeNorPlan()
    {
        var place = await SavedPlaceAsync("Planner guarded");
        var other = await SavedPlaceAsync("Planner elsewhere");
        Assert.Empty(await Planner(Educator(place)).AddAsync(place.Room.Id, new PlannedActivityInput(NextMonday, "Leaf rubbings", null, LearningFoundation.None)));
        var id = (await Planner(Educator(place)).WeekAsync(place.Room.Id, NextMonday))!.Days[0].Activities.Single().Id;

        foreach (var outsider in new[]
        {
            Educator(place, place.West.Id), SignedInDatabase.Person(place.Organisation.Id, Role.Parent, null),
            SignedInDatabase.Person(other.Organisation.Id, Role.Owner, null),
        })
        {
            var planner = Planner(outsider);
            Assert.DoesNotContain(place.Room.Id, (await planner.RoomsAsync()).Select(r => r.Id));
            Assert.Null(await planner.WeekAsync(place.Room.Id, NextMonday));
            Assert.Equal([PlannerService.RoomNotFound], await planner.AddAsync(place.Room.Id, new PlannedActivityInput(NextMonday, "Outsider", null, LearningFoundation.None)));
            Assert.False(await planner.RemoveAsync(id));
        }
        Assert.Single((await Planner(Educator(place)).WeekAsync(place.Room.Id, NextMonday))!.Days[0].Activities);

        // The database itself refuses a row for another organisation.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await db.PlannedActivities.CountAsync(a => a.Id == id));
        db.PlannedActivities.Add(new PlannedActivity
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, RoomId = place.Room.Id, Day = NextMonday,
            Title = "Outsider", PlannedAtUtc = DateTimeOffset.UtcNow, PlannedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }
}
