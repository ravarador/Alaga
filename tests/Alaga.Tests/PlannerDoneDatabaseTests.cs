using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Planner;
using Alaga.Web.Reports;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.2, task 2: marking a planned activity done, against SQL Server. On its day, an
/// educator marks it done with the children who took part, from those in the room who are checked
/// in; each gets an activity entry in their daily report, which can be changed for one child alone.
/// It can't be marked on another day, for a child who isn't checked in, or twice (even at once);
/// once done it stays on the plan. Another centre's educator and another organisation can't mark it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class PlannerDoneDatabaseTests(AspireAppFixture fixture)
{
    private sealed record Place(Organisation Organisation, Centre Centre, Centre West, Room Room, Child Maya, Child Leo, Child Aria);

    /// <summary>A Wednesday in Toronto: 10:00 local is 15:00 UTC.</summary>
    private static readonly DateOnly Day = new(2026, 11, 18);

    private static readonly DateTimeOffset Now = new(2026, 11, 18, 15, 0, 0, TimeSpan.Zero);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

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
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, west, room, Child("Maya", "Santos"), Child("Leo", "Okafor"), Child("Aria", "Chen"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west, room, place.Maya, place.Leo, place.Aria);
        await db.SaveChangesAsync();
        return place;
    }

    private static ClaimsPrincipal Educator(Place place, Guid? centreId = null) =>
        SignedInDatabase.Person(place.Organisation.Id, Role.Educator, centreId ?? place.Centre.Id, "Eve Educator");

    private PlannerService Planner(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new FixedTime(Now));

    private ReportService Reports(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System);

    private async Task CheckInAsync(Place place, Child child)
    {
        var user = Educator(place);
        var attendance = new AttendanceService(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System);
        var result = await attendance.RecordAsync(new AttendanceInput(
            Guid.NewGuid(), place.Centre.Id, AttendanceKind.ChildCheckedIn, Now.AddHours(-2), ChildId: child.Id, RoomId: place.Room.Id));
        Assert.Equal(AttendanceOutcome.Stored, result.Outcome);
    }

    private async Task<Guid> PlannedAsync(Place place, DateOnly day, string title)
    {
        Assert.Empty(await Planner(Educator(place)).AddAsync(place.Room.Id, new PlannedActivityInput(day, title, null, LearningFoundation.Expression)));
        var week = (await Planner(Educator(place)).WeekAsync(place.Room.Id, day))!;
        return week.Days.Single(d => d.Day == day).Activities.Single(a => a.Title == title).Id;
    }

    [Fact]
    public async Task OnItsDay_AnActivityMarkedDone_IsInTheReportOfEachChildWhoTookPart_AndEachCanBeChanged()
    {
        var place = await SavedPlaceAsync("Planner done");
        await CheckInAsync(place, place.Maya);
        await CheckInAsync(place, place.Leo);
        var leaves = await PlannedAsync(place, Day, "Leaf rubbings");
        var tomorrow = await PlannedAsync(place, Day.AddDays(1), "Water table");
        var educator = Planner(Educator(place));

        // Aria isn't checked in, so she isn't offered.
        Assert.Equal(["Leo Okafor", "Maya Santos"], (await educator.TakingPartAsync(leaves)).Select(c => c.Name));
        Assert.Empty(await educator.TakingPartAsync(tomorrow));

        Assert.Equal(["Choose the children who took part."], await educator.MarkDoneAsync(leaves, []));
        Assert.Equal(["Aria isn't checked in today, so their report isn't open."], await educator.MarkDoneAsync(leaves, [place.Maya.Id, place.Aria.Id]));
        Assert.Equal(["It is planned for Thursday, November 19: mark it done on that day."], await educator.MarkDoneAsync(tomorrow, [place.Maya.Id]));
        Assert.Empty(await educator.MarkDoneAsync(leaves, [place.Maya.Id, place.Leo.Id]));
        Assert.Equal([PlannerService.AlreadyDone], await educator.MarkDoneAsync(leaves, [place.Maya.Id]));
        Assert.Empty(await educator.TakingPartAsync(leaves));
        // Done, it stays on the plan: the reports point at it.
        Assert.False(await educator.RemoveAsync(leaves));

        var done = (await educator.WeekAsync(place.Room.Id, Day))!.Days.Single(d => d.Day == Day).Activities.Single();
        Assert.Equal((true, "Eve Educator"), (done.IsDone, done.DoneByName));
        Assert.Equal(["Leo Okafor", "Maya Santos"], done.DoneFor!);
        Assert.Equal(Now, done.DoneAtUtc);

        // Each child has their own entry: changing Maya's leaves Leo's as it was.
        var reports = Reports(Educator(place));
        var day = await reports.DayAsync(place.Centre.Id, Day);
        string Activities(ReportDay d, Child child) =>
            string.Join(" | ", d.Reports.Single(r => r.ChildId == child.Id).Entries.Where(e => e.Kind == ReportEntryKind.Activity).Select(e => e.Text));
        Assert.Equal(("Leaf rubbings", "Leaf rubbings"), (Activities(day, place.Maya), Activities(day, place.Leo)));
        var mayas = day.Reports.Single(r => r.ChildId == place.Maya.Id).Entries.Single(e => e.Kind == ReportEntryKind.Activity);
        var change = new ReportEntryInput(Guid.NewGuid(), place.Centre.Id, place.Maya.Id, ReportEntryKind.Activity, Now.AddMinutes(5),
            ReplacesEntryId: mayas.Id, Text: "Leaf rubbings: Maya chose red and gold leaves");
        Assert.Equal(AttendanceOutcome.Stored, (await reports.RecordAsync(change)).Outcome);
        day = await reports.DayAsync(place.Centre.Id, Day);
        Assert.Equal(("Leaf rubbings: Maya chose red and gold leaves", "Leaf rubbings"), (Activities(day, place.Maya), Activities(day, place.Leo)));
        // Aria wasn't checked in: she has no report that day, and nothing went in it.
        Assert.DoesNotContain(day.Reports, r => r.ChildId == place.Aria.Id);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal(2, await db.ReportEntries.CountAsync(e => e.PlannedActivityId == leaves));
        var audit = await db.AuditLog.Where(e => e.EntityType == "PlannedActivity" && e.EntityId == leaves.ToString()).OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(["Activity planned: Leaf rubbings", "Activity marked done: Leaf rubbings"],
            audit.Select(e => AuditWords.Describe(e.EntityType, e.Action, e.Changes, "Leaf rubbings").Summary));
        Assert.Equal(2, await db.AuditLog.CountAsync(e => e.EntityType == "ReportEntry" && e.Action == AuditAction.Added && e.Changes.Contains(leaves.ToString())));
    }

    [Fact]
    public async Task TwoPeopleMarkingAtOnce_PutItInTheReportsOnce()
    {
        var place = await SavedPlaceAsync("Planner done at once");
        await CheckInAsync(place, place.Maya);
        // Several times, as two requests can meet at different points.
        for (var i = 0; i < 5; i++)
        {
            var activity = await PlannedAsync(place, Day, $"Leaf rubbings {i}");
            var results = await Task.WhenAll(
                Planner(Educator(place)).MarkDoneAsync(activity, [place.Maya.Id]),
                Planner(Educator(place)).MarkDoneAsync(activity, [place.Maya.Id]));

            Assert.Single(results, r => r.Count == 0);
            Assert.Single(results, r => r.SequenceEqual([PlannerService.AlreadyDone]));
            await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
            Assert.Equal(1, await db.ReportEntries.CountAsync(e => e.PlannedActivityId == activity));
        }
    }

    [Fact]
    public async Task AnotherCentresEducator_AndAnotherOrganisation_CantMarkItDone()
    {
        var place = await SavedPlaceAsync("Planner done guarded");
        var other = await SavedPlaceAsync("Planner done elsewhere");
        await CheckInAsync(place, place.Maya);
        var leaves = await PlannedAsync(place, Day, "Leaf rubbings");

        foreach (var outsider in new[] { Educator(place, place.West.Id), SignedInDatabase.Person(other.Organisation.Id, Role.Owner, null) })
        {
            Assert.Equal([PlannerService.ActivityNotFound], await Planner(outsider).MarkDoneAsync(leaves, [place.Maya.Id]));
            Assert.Empty(await Planner(outsider).TakingPartAsync(leaves));
        }
        // A child of another organisation isn't at this centre.
        await CheckInAsync(other, other.Maya);
        Assert.Equal(["A child who took part isn't at this centre."], await Planner(Educator(place)).MarkDoneAsync(leaves, [other.Maya.Id]));

        // The database refuses a report entry pointing at another centre's planned activity.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        db.ReportEntries.Add(new ReportEntry
        {
            Id = Guid.NewGuid(), OrganisationId = other.Organisation.Id, CentreId = other.Centre.Id, ChildId = other.Maya.Id,
            Kind = ReportEntryKind.Activity, Text = "Leaf rubbings", OccurredAtUtc = Now, ReceivedAtUtc = Now, PlannedActivityId = leaves,
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(0, await db.PlannedActivities.CountAsync(a => a.Id == leaves));
    }
}
