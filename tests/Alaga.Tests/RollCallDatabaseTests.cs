using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Safety;
using Alaga.Web.Schedule;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.5, task 3: emergency roll calls against SQL Server. The director starts one: it
/// lists, room by room, the children checked in and the staff on the clock or in a room at that
/// moment, and not those checked out or clocked out. Each is marked accounted for once, and the
/// roll call ends with the last. Educators, another centre's director and another organisation
/// can't see or mark one; the database keeps marks and the end as they were.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class RollCallDatabaseTests(AspireAppFixture fixture)
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    // Thursday, December 10, 2026, 2:30 PM in Toronto.
    private static readonly DateOnly Day = new(2026, 12, 10);

    private static DateTimeOffset At(int hour, int minute = 0) => TimesheetRules.UtcOf(Day, new TimeOnly(hour, minute), Toronto);

    /// <summary>A clock the test sets.</summary>
    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed record Place(
        Organisation Organisation, Centre Centre, Centre West, Room BusyBees, Room TinySteps,
        Child Maya, Child Aria, Child Leo, Child Isla, StaffMember Liam, StaffMember Amara, StaffMember Rosa, StaffMember Grace);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now };
        Room Room(string roomName, AgeGroup group) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = roomName, AgeGroup = group, LicensedCapacity = 15, CreatedAtUtc = now,
        };
        var busyBees = Room("Busy Bees", AgeGroup.Toddler);
        var tinySteps = Room("Tiny Steps", AgeGroup.Infant);
        Child Child(string first, string last, Room room) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        StaffMember Member(string fullName) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = fullName, Kind = StaffKind.Employee,
            StartDate = new DateOnly(2024, 1, 8), CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, west, busyBees, tinySteps,
            Child("Maya", "Santos", busyBees), Child("Aria", "Chen", busyBees), Child("Leo", "Okafor", busyBees), Child("Isla", "Brown", tinySteps),
            Member("Liam Fraser"), Member("Amara Osei"), Member("Rosa Bianchi"), Member("Grace Mensah"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west, busyBees, tinySteps, place.Maya, place.Aria, place.Leo, place.Isla, place.Liam, place.Amara, place.Rosa, place.Grace);
        AttendanceEvent Event(AttendanceKind kind, DateTimeOffset at, Child? child = null, StaffMember? member = null, Room? room = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Kind = kind, OccurredAtUtc = at, ReceivedAtUtc = at,
            ChildId = child?.Id, StaffMemberId = member?.Id, RoomId = room?.Id,
        };
        // Maya and Aria in Busy Bees, Isla in Tiny Steps; Leo came and went. Liam is signed in to Busy Bees.
        db.AttendanceEvents.AddRange(
            Event(AttendanceKind.ChildCheckedIn, At(8, 0), child: place.Maya, room: busyBees),
            Event(AttendanceKind.ChildCheckedIn, At(8, 10), child: place.Aria, room: busyBees),
            Event(AttendanceKind.ChildCheckedIn, At(8, 20), child: place.Isla, room: tinySteps),
            Event(AttendanceKind.ChildCheckedIn, At(8, 30), child: place.Leo, room: busyBees),
            Event(AttendanceKind.ChildCheckedOut, At(12, 0), child: place.Leo),
            Event(AttendanceKind.StaffSignedIn, At(7, 55), member: place.Liam, room: busyBees));
        TimePunch Punch(StaffMember member, TimePunchKind kind, DateTimeOffset at) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, StaffMemberId = member.Id, Kind = kind, AtUtc = at, RecordedByName = member.FullName,
        };
        // Amara and Rosa are on the clock (Amara on a break) but in no room; Grace clocked out.
        db.TimePunches.AddRange(
            Punch(place.Amara, TimePunchKind.ClockIn, At(7, 0)),
            Punch(place.Amara, TimePunchKind.BreakStart, At(14, 0)),
            Punch(place.Rosa, TimePunchKind.ClockIn, At(9, 0)),
            Punch(place.Grace, TimePunchKind.ClockIn, At(7, 0)),
            Punch(place.Grace, TimePunchKind.ClockOut, At(13, 0)));
        await db.SaveChangesAsync();
        return place;
    }

    private RollCallService RollCalls(ClaimsPrincipal user, TimeProvider time) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, time);

    private static ClaimsPrincipal Director(Place place, string name = "Dana Director") =>
        SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id, name);

    [Fact]
    public async Task ARollCall_ListsWhoIsPresent_RoomByRoom_AndEndsWhenEveryoneIsAccountedFor()
    {
        var place = await SavedPlaceAsync("Roll call");
        var clock = new SettableTime(At(14, 30));
        var director = RollCalls(Director(place), clock);

        Assert.Equal(["Say why: for example \"Fire alarm\" or \"Fire drill\"."], (await director.StartAsync(place.Centre.Id, " ")).Problems);
        var (id, problems) = await director.StartAsync(place.Centre.Id, " Fire alarm ");
        Assert.Empty(problems);
        // Pressing it again opens the same one.
        Assert.Equal(id, (await director.StartAsync(place.Centre.Id, "Fire alarm")).Id);

        var view = await director.ViewAsync(id!.Value);
        Assert.Equal(("Fire alarm", "Dana Director", false), (view!.Reason, view.StartedByName, view.Ended));
        Assert.Equal(["Busy Bees", "Tiny Steps", "Staff not in a room"], view.Rooms.Select(r => r.Name));
        Assert.Equal(["Aria Chen", "Maya Santos"], view.Rooms[0].Children.Select(p => p.Name));
        Assert.Equal(["Liam Fraser"], view.Rooms[0].Staff.Select(p => p.Name));
        Assert.Equal(["Isla Brown"], view.Rooms[1].Children.Select(p => p.Name));
        Assert.Equal(["Amara Osei", "Rosa Bianchi"], view.Rooms[2].Staff.Select(p => p.Name));
        Assert.Equal((0, 6), (view.Accounted, view.Total));

        var everyone = view.Rooms.SelectMany(r => r.Children.Concat(r.Staff)).ToList();
        Assert.Empty(await director.AccountAsync(id.Value, everyone[0].EntryId));
        // A second director marking the same person at the same time is fine, and keeps the first mark.
        clock.Now += TimeSpan.FromMinutes(1);
        Assert.Empty(await RollCalls(Director(place, "Second Director"), clock).AccountAsync(id.Value, everyone[0].EntryId));
        Assert.Equal([RollCallService.NotFound], await director.AccountAsync(id.Value, Guid.NewGuid()));
        foreach (var person in everyone.Skip(1))
        {
            Assert.Empty(await director.AccountAsync(id.Value, person.EntryId));
        }
        view = await director.ViewAsync(id.Value);
        Assert.Equal((6, 6, true, "Dana Director"), (view!.Accounted, view.Total, view.Ended, view.EndedByName));
        Assert.Equal("Dana Director", view.Rooms[0].Children[0].AccountedByName);

        // A new roll call can start once that one has ended; ended early, those not found stay so.
        var second = (await director.StartAsync(place.Centre.Id, "Fire drill")).Id!.Value;
        Assert.NotEqual(id, second);
        Assert.Empty(await director.EndAsync(second));
        var secondView = await director.ViewAsync(second);
        Assert.Equal((0, true), (secondView!.Accounted, secondView.Ended));
        Assert.Equal([RollCallService.AlreadyEnded],
            await director.AccountAsync(second, secondView.Rooms[0].Children[0].EntryId));
        var list = await director.ListAsync(place.Centre.Id);
        Assert.Equal([("Fire drill", 0, 6), ("Fire alarm", 6, 6)], list!.RollCalls.Select(r => (r.Reason, r.Accounted, r.Total)));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var audit = await db.AuditLog.Where(e => e.EntityType == "EmergencyRollCall" || e.EntityType == "EmergencyRollCallEntry").ToListAsync();
        var summaries = audit.Select(e => AuditWords.Describe(e.EntityType, e.Action, e.Changes, null).Summary).ToList();
        Assert.Contains("Emergency roll call started: Fire alarm", summaries);
        Assert.Equal(2, summaries.Count(s => s == "Emergency roll call ended"));
        Assert.Equal(6, summaries.Count(s => s == "Roll call: accounted for"));

        // The marks and the end can't be changed or deleted.
        var entry = await db.EmergencyRollCallEntries.FirstAsync(e => e.RollCallId == id.Value);
        foreach (var (sql, key) in new[]
        {
            ("UPDATE EmergencyRollCallEntries SET AccountedByName = 'Changed' WHERE Id = {0}", entry.Id),
            ("UPDATE EmergencyRollCallEntries SET AccountedAtUtc = NULL, AccountedByName = NULL WHERE Id = {0}", entry.Id),
            ("DELETE FROM EmergencyRollCallEntries WHERE Id = {0}", entry.Id),
            ("UPDATE EmergencyRollCalls SET EndedAtUtc = NULL, EndedByName = NULL WHERE Id = {0}", id.Value),
            ("UPDATE EmergencyRollCalls SET Reason = 'Changed' WHERE Id = {0}", id.Value),
        })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, key));
            Assert.Equal(51000, error.Number);
        }
    }

    [Fact]
    public async Task TheLastTwoPeople_MarkedAtTheSameMoment_EndTheRollCall()
    {
        var place = await SavedPlaceAsync("Roll call together");
        var clock = new SettableTime(At(14, 30));
        var director = RollCalls(Director(place), clock);
        var id = (await director.StartAsync(place.Centre.Id, "Fire alarm")).Id!.Value;
        var everyone = (await director.ViewAsync(id))!.Rooms.SelectMany(r => r.Children.Concat(r.Staff)).ToList();
        foreach (var person in everyone.SkipLast(2))
        {
            Assert.Empty(await director.AccountAsync(id, person.EntryId));
        }

        // Neither saves until both have looked, so each sees the other still missing.
        var together = new BothHaveLooked();
        RollCallService Marking(string name) =>
            new(new SignedInDatabase(fixture, Director(place, name), together), new CurrentUser { User = Director(place, name) }, clock);
        var problems = await Task.WhenAll(
            Marking("Dana Director").AccountAsync(id, everyone[^1].EntryId),
            Marking("Second Director").AccountAsync(id, everyone[^2].EntryId));

        Assert.All(problems, Assert.Empty);
        var view = await director.ViewAsync(id);
        Assert.Equal((6, 6, true), (view!.Accounted, view.Total, view.Ended));
    }

    [Fact]
    public async Task OnlyTheCentresManagers_StartSeeAndMarkRollCalls()
    {
        var place = await SavedPlaceAsync("Roll call guarded");
        var other = await SavedPlaceAsync("Roll call elsewhere");
        var clock = new SettableTime(At(14, 30));
        var id = (await RollCalls(Director(place), clock).StartAsync(place.Centre.Id, "Fire alarm")).Id!.Value;
        var entryId = (await RollCalls(Director(place), clock).ViewAsync(id))!.Rooms[0].Children[0].EntryId;
        foreach (var user in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Director, other.Centre.Id),
        })
        {
            var rollCalls = RollCalls(user, clock);
            Assert.Null(await rollCalls.ListAsync(place.Centre.Id));
            Assert.Null(await rollCalls.ViewAsync(id));
            Assert.Equal([RollCallService.CentreNotFound], (await rollCalls.StartAsync(place.Centre.Id, "Fire alarm")).Problems);
            Assert.Equal([RollCallService.NotFound], await rollCalls.AccountAsync(id, entryId));
            Assert.Equal([RollCallService.NotFound], await rollCalls.EndAsync(id));
        }

        await using var otherDb = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await otherDb.EmergencyRollCallEntries.CountAsync(e => e.RollCallId == id));
        otherDb.EmergencyRollCallEntries.Add(new EmergencyRollCallEntry
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, RollCallId = id,
            Kind = RollCallPersonKind.Child, PersonId = Guid.NewGuid(), Name = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => otherDb.SaveChangesAsync());
    }
}
