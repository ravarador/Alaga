using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.2, task 3: attendance events stored through <see cref="AttendanceService"/> in the
/// real SQL Server. Sending an event twice stores it once; events are never changed or deleted;
/// each organisation's events stay apart; and every event is in the audit log.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AttendanceDatabaseTests(AspireAppFixture fixture)
{
    private sealed record Place(Organisation Organisation, Centre Centre, Room BusyBees, Room TinySteps, Child Maya, Child Leo, StaffMember Grace);

    private static Place NewPlace(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} centre", CreatedAtUtc = now };
        Room Room(string roomName) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = roomName,
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
        };
        var busyBees = Room("Busy Bees");
        var tinySteps = Room("Tiny Steps");
        Child Child(string first) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = busyBees.Id,
            FirstName = first, LastName = "Santos", DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        var grace = new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = "Grace Mensah",
            Kind = StaffKind.Employee, CreatedAtUtc = now,
        };
        return new Place(organisation, centre, busyBees, tinySteps, Child("Maya"), Child("Leo"), grace);
    }

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var place = NewPlace(name);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(place.Organisation, place.Centre, place.BusyBees, place.TinySteps, place.Maya, place.Leo, place.Grace);
        await db.SaveChangesAsync();
        return place;
    }

    private static ClaimsPrincipal Person(Place place, Role role, Guid? centreId = null) => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new Claim(AlagaClaims.DisplayName, $"Test {role}"),
            new Claim(AlagaClaims.OrganisationId, place.Organisation.Id.ToString()),
            new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(role, centreId ?? (role == Role.Owner ? null : place.Centre.Id))),
        ],
        authenticationType: "Test"));

    /// <summary>The service as the web app builds it for a signed-in person: scoped to their organisation, audited as them.</summary>
    private AttendanceService ServiceFor(ClaimsPrincipal user, TimeProvider? time = null) =>
        new(new Factory(fixture, user), new CurrentUser { User = user }, time ?? TimeProvider.System);

    private sealed class Factory(AspireAppFixture fixture, ClaimsPrincipal user) : IDbContextFactory<AlagaDbContext>
    {
        public AlagaDbContext CreateDbContext() => CreateDbContextAsync().GetAwaiter().GetResult();

        public Task<AlagaDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            var scope = AlagaClaims.OrganisationIdOf(user) is { } id ? TenantScope.ForOrganisation(id) : TenantScope.None;
            return fixture.OpenDatabaseAsync(scope, new FixedAuditActor(AlagaClaims.UserIdOf(user), AlagaClaims.DisplayNameOf(user)));
        }
    }

    private static AttendanceInput CheckIn(Place place, Child child, Room room, DateTimeOffset at, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), place.Centre.Id, AttendanceKind.ChildCheckedIn, at, ChildId: child.Id, RoomId: room.Id);

    private static DateOnly TorontoDate(DateTimeOffset at) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);

    [Fact]
    public async Task ACheckIn_IsStored_AndShowsWhoIsWhere()
    {
        var place = await SavedPlaceAsync("Attendance stored");
        var educator = ServiceFor(Person(place, Role.Educator));
        var at = DateTimeOffset.UtcNow.AddMinutes(-30);

        Assert.Equal(AttendanceOutcome.Stored, (await educator.RecordAsync(CheckIn(place, place.Maya, place.BusyBees, at))).Outcome);
        Assert.Equal(AttendanceOutcome.Stored, (await educator.RecordAsync(new AttendanceInput(
            Guid.NewGuid(), place.Centre.Id, AttendanceKind.StaffSignedIn, at, StaffMemberId: place.Grace.Id, RoomId: place.BusyBees.Id))).Outcome);

        var day = await educator.DayAsync(place.Centre.Id, TorontoDate(at));
        Assert.Equal([place.Maya.Id], day.Presence.ChildrenIn(place.BusyBees.Id));
        Assert.Equal([place.Grace.Id], day.Presence.StaffIn(place.BusyBees.Id));
        Assert.Equal(2, day.Events.Count);
    }

    [Fact]
    public async Task SendingTwice_StoresOnce()
    {
        var place = await SavedPlaceAsync("Attendance twice");
        var educator = ServiceFor(Person(place, Role.Educator));
        var input = CheckIn(place, place.Maya, place.BusyBees, DateTimeOffset.UtcNow.AddMinutes(-1));

        var first = await educator.RecordAsync(input);
        var second = await educator.RecordAsync(input);
        // Another event sent twice at once, over two connections: one stores it, the other finds it stored.
        var again = input with { EventId = Guid.NewGuid() };
        var both = await Task.WhenAll(educator.RecordAsync(again), educator.RecordAsync(again));

        Assert.Equal((AttendanceOutcome.Stored, AttendanceOutcome.AlreadyStored), (first.Outcome, second.Outcome));
        Assert.Equal(
            [AttendanceOutcome.Stored, AttendanceOutcome.AlreadyStored],
            both.Select(r => r.Outcome).Order());
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal(1, await db.AttendanceEvents.CountAsync(e => e.Id == input.EventId));
        Assert.Equal(1, await db.AttendanceEvents.CountAsync(e => e.Id == again.EventId));
    }

    [Fact]
    public async Task TheSameId_WithDifferentDetails_IsRefused()
    {
        var place = await SavedPlaceAsync("Attendance same id");
        var educator = ServiceFor(Person(place, Role.Educator));
        var input = CheckIn(place, place.Maya, place.BusyBees, DateTimeOffset.UtcNow.AddMinutes(-1));
        await educator.RecordAsync(input);

        var result = await educator.RecordAsync(input with { RoomId = place.TinySteps.Id });

        Assert.Equal(AttendanceResult.Refuse("Another event was already stored with this id."), result);
    }

    [Fact]
    public async Task Events_ThatDontFit_AreRefused()
    {
        var place = await SavedPlaceAsync("Attendance refused");
        var other = await SavedPlaceAsync("Attendance refused, other centre");
        var educator = ServiceFor(Person(place, Role.Educator));
        var now = DateTimeOffset.UtcNow;

        async Task<string?> Refused(AttendanceInput input)
        {
            var result = await educator.RecordAsync(input);
            Assert.Equal(AttendanceOutcome.Refused, result.Outcome);
            return result.Reason;
        }

        Assert.Equal("That child isn't at this centre.", await Refused(CheckIn(place, other.Maya, place.BusyBees, now)));
        Assert.Equal("That room isn't at this centre.", await Refused(CheckIn(place, place.Maya, other.BusyBees, now)));
        Assert.Equal("The event's time is later than now. Check the device's clock.", await Refused(CheckIn(place, place.Maya, place.BusyBees, now.AddMinutes(10))));
        Assert.Equal(
            "ChildCheckedIn events need a child and a room, and nothing else.",
            await Refused(new AttendanceInput(Guid.NewGuid(), place.Centre.Id, AttendanceKind.ChildCheckedIn, now, ChildId: place.Maya.Id)));
        Assert.Equal(
            "That staff member isn't at this centre.",
            await Refused(new AttendanceInput(Guid.NewGuid(), place.Centre.Id, AttendanceKind.StaffSignedIn, now, StaffMemberId: other.Grace.Id, RoomId: place.BusyBees.Id)));
        Assert.Equal(
            "The event to undo isn't stored at this centre yet.",
            await Refused(new AttendanceInput(Guid.NewGuid(), place.Centre.Id, AttendanceKind.Undone, now, UndoesEventId: Guid.NewGuid())));
        Assert.Equal("You can't record attendance at this centre.", await Refused(CheckIn(other, other.Maya, other.BusyBees, now)));
    }

    [Theory]
    [InlineData(Role.Owner, true)]
    [InlineData(Role.Director, true)]
    [InlineData(Role.Educator, true)]
    [InlineData(Role.BillingAdmin, false)]
    [InlineData(Role.Parent, false)]
    public async Task WhoMayRecordAttendance(Role role, bool may)
    {
        var place = await SavedPlaceAsync($"Attendance by {role}");

        var result = await ServiceFor(Person(place, role)).RecordAsync(CheckIn(place, place.Maya, place.BusyBees, DateTimeOffset.UtcNow));

        Assert.Equal(may ? AttendanceOutcome.Stored : AttendanceOutcome.Refused, result.Outcome);
        if (!may)
        {
            await Assert.ThrowsAsync<AttendanceRefusedException>(() => ServiceFor(Person(place, role)).DayAsync(place.Centre.Id, TorontoDate(DateTimeOffset.UtcNow)));
        }
    }

    [Fact]
    public async Task ALateEvent_AndAnUndo_PutTheDayRight()
    {
        var place = await SavedPlaceAsync("Attendance corrections");
        var educator = ServiceFor(Person(place, Role.Educator));
        var now = DateTimeOffset.UtcNow;

        // Leo is checked in by mistake, then the mistake is undone.
        var mistake = CheckIn(place, place.Leo, place.BusyBees, now.AddMinutes(-20));
        await educator.RecordAsync(mistake);
        Assert.Equal(AttendanceOutcome.Stored, (await educator.RecordAsync(new AttendanceInput(
            Guid.NewGuid(), place.Centre.Id, AttendanceKind.Undone, now.AddMinutes(-19), UndoesEventId: mistake.EventId))).Outcome);
        // Maya moved; the check-in from an offline tablet arrives after the move, with its own earlier time.
        await educator.RecordAsync(new AttendanceInput(Guid.NewGuid(), place.Centre.Id, AttendanceKind.ChildMoved, now.AddMinutes(-10), ChildId: place.Maya.Id, RoomId: place.TinySteps.Id));
        await educator.RecordAsync(CheckIn(place, place.Maya, place.BusyBees, now.AddMinutes(-40)));

        var day = await educator.DayAsync(place.Centre.Id, TorontoDate(now.AddMinutes(-40)));

        Assert.Equal([place.Maya.Id], day.Presence.ChildrenIn(place.TinySteps.Id));
        Assert.Empty(day.Presence.ChildrenIn(place.BusyBees.Id));
        Assert.False(day.Presence.Children.ContainsKey(place.Leo.Id));
    }

    [Fact]
    public async Task AnUndo_CantBeUndone()
    {
        var place = await SavedPlaceAsync("Attendance undo undo");
        var educator = ServiceFor(Person(place, Role.Educator));
        var now = DateTimeOffset.UtcNow;
        var checkIn = CheckIn(place, place.Leo, place.BusyBees, now.AddMinutes(-5));
        var undo = new AttendanceInput(Guid.NewGuid(), place.Centre.Id, AttendanceKind.Undone, now.AddMinutes(-4), UndoesEventId: checkIn.EventId);
        await educator.RecordAsync(checkIn);
        await educator.RecordAsync(undo);

        var result = await educator.RecordAsync(undo with { EventId = Guid.NewGuid(), UndoesEventId = undo.EventId });

        Assert.Equal("An undo can't be undone. Record the event again instead.", result.Reason);
    }

    [Fact]
    public async Task Events_CantBeChangedOrDeleted()
    {
        var place = await SavedPlaceAsync("Attendance append-only");
        var input = CheckIn(place, place.Maya, place.BusyBees, DateTimeOffset.UtcNow);
        await ServiceFor(Person(place, Role.Director)).RecordAsync(input);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var update = await Assert.ThrowsAsync<SqlException>(() =>
            db.Database.ExecuteSqlAsync($"UPDATE AttendanceEvents SET RoomId = {place.TinySteps.Id} WHERE Id = {input.EventId}"));
        var delete = await Assert.ThrowsAsync<SqlException>(() =>
            db.Database.ExecuteSqlAsync($"DELETE FROM AttendanceEvents WHERE Id = {input.EventId}"));

        Assert.Contains("append-only", update.Message);
        Assert.Contains("append-only", delete.Message);
        Assert.Equal(place.BusyBees.Id, (await db.AttendanceEvents.SingleAsync(e => e.Id == input.EventId)).RoomId);
    }

    [Fact]
    public async Task EveryEvent_IsInTheAuditLog_AsWhoRecordedIt()
    {
        var place = await SavedPlaceAsync("Attendance audited");
        var educator = Person(place, Role.Educator);
        var input = new AttendanceInput(Guid.NewGuid(), place.Centre.Id, AttendanceKind.ChildAbsent, DateTimeOffset.UtcNow, ChildId: place.Leo.Id, Note: "  Fever  ");

        await ServiceFor(educator).RecordAsync(input);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var stored = await db.AttendanceEvents.SingleAsync(e => e.Id == input.EventId);
        Assert.Equal(("Fever", AlagaClaims.UserIdOf(educator)), (stored.Note, stored.RecordedByUserId));
        var entry = await db.AuditLog.SingleAsync(e => e.EntityType == "AttendanceEvent" && e.EntityId == input.EventId.ToString());
        Assert.Equal((AuditAction.Added, "Test Educator"), (entry.Action, entry.ActorName));
        Assert.Contains("\"ChildAbsent\"", entry.Changes);
    }

    [Fact]
    public async Task AnotherOrganisation_SeesNoEvents_EvenWithoutTheQueryFilter()
    {
        var a = await SavedPlaceAsync("Organisation A (attendance)");
        var b = await SavedPlaceAsync("Organisation B (attendance)");
        var input = CheckIn(a, a.Maya, a.BusyBees, DateTimeOffset.UtcNow);
        await ServiceFor(Person(a, Role.Educator)).RecordAsync(input);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(b.Organisation.Id));

        Assert.False(await db.AttendanceEvents.AnyAsync(e => e.Id == input.EventId));
        Assert.False(await db.AttendanceEvents.IgnoreQueryFilters([AlagaDbContext.TenantFilter]).AnyAsync(e => e.Id == input.EventId));
        var rawCount = await db.Database
            .SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM AttendanceEvents WHERE Id = {input.EventId}")
            .SingleAsync();
        Assert.Equal(0, rawCount);

        // Organisation B can't reuse A's event id to learn about it, or store over it.
        var reuse = await ServiceFor(Person(b, Role.Educator)).RecordAsync(input with { CentreId = b.Centre.Id, ChildId = b.Maya.Id, RoomId = b.BusyBees.Id });
        Assert.Equal(AttendanceResult.Refuse("Another event was already stored with this id."), reuse);
    }

    [Fact]
    public async Task SavingAnEventIntoAnotherOrganisation_IsRefused()
    {
        var a = await SavedPlaceAsync("Organisation A (refused attendance)");
        var b = await SavedPlaceAsync("Organisation B (refused attendance)");

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(b.Organisation.Id));
        db.AttendanceEvents.Add(new AttendanceEvent
        {
            Id = Guid.NewGuid(), OrganisationId = a.Organisation.Id, CentreId = a.Centre.Id, Kind = AttendanceKind.ChildAbsent,
            ChildId = a.Maya.Id, OccurredAtUtc = DateTimeOffset.UtcNow, ReceivedAtUtc = DateTimeOffset.UtcNow,
        });

        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task AnEvent_CantPointAtAnotherOrganisationsChild()
    {
        var a = await SavedPlaceAsync("Organisation A (attendance keys)");
        var b = await SavedPlaceAsync("Organisation B (attendance keys)");

        // System scope skips the save check, so this tests the database's own foreign keys.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AttendanceEvents.Add(new AttendanceEvent
        {
            Id = Guid.NewGuid(), OrganisationId = a.Organisation.Id, CentreId = a.Centre.Id, Kind = AttendanceKind.ChildCheckedIn,
            ChildId = b.Maya.Id, RoomId = a.BusyBees.Id, OccurredAtUtc = DateTimeOffset.UtcNow, ReceivedAtUtc = DateTimeOffset.UtcNow,
        });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("FK_AttendanceEvents_Children_OrganisationId_ChildId", error.InnerException?.Message);
    }

    [Fact]
    public async Task AnEvent_MustHaveTheShapeOfItsKind()
    {
        var place = await SavedPlaceAsync("Attendance shape");

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AttendanceEvents.Add(new AttendanceEvent
        {
            // A check-in with no room.
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, Kind = AttendanceKind.ChildCheckedIn,
            ChildId = place.Maya.Id, OccurredAtUtc = DateTimeOffset.UtcNow, ReceivedAtUtc = DateTimeOffset.UtcNow,
        });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_AttendanceEvents_Shape", error.InnerException?.Message);
    }
}
