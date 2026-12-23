using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 18, against SQL Server: a child leaves for school, or on their own, only while a
/// parent's permission stands. The centre's managers record it and its end; every row is kept; the
/// attendance checks it whatever a device sends; and another organisation neither sees nor adds one.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class LeavingPermissionDatabaseTests(AspireAppFixture fixture)
{
    // Tuesday, January 12, 2027, in Calgary (UTC-6 all year).
    private static DateTimeOffset At(int hour, int minute = 0) => new DateTimeOffset(2027, 1, 12, hour, minute, 0, TimeSpan.FromHours(-6)).ToUniversalTime();

    private const string NotForSchool = "No parent has allowed Aiden Murray to leave for school. A director records it on the child's page.";

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed record Place(Guid OrganisationId, Guid Centre, Guid Room, Guid Aiden, Guid Uncle, Clock Clock)
    {
        public ClaimsPrincipal Director { get; } = SignedInDatabase.Person(OrganisationId, Role.Director, Centre, "Dana Director");
        public ClaimsPrincipal Educator { get; } = SignedInDatabase.Person(OrganisationId, Role.Educator, Centre, "Ben Carter");
    }

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var (now, id) = (At(6), Guid.NewGuid());
        var centre = new Centre
        {
            Id = Guid.NewGuid(), OrganisationId = id, Name = $"{name} centre", Province = Provinces.Alberta, TimeZoneId = "America/Edmonton",
            OpensAt = new TimeOnly(7, 0), ClosesAt = new TimeOnly(18, 0), CreatedAtUtc = now,
        };
        var room = new Room { Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, Name = "Homework Club", AgeGroup = AgeGroup.OutOfSchoolCare, LicensedCapacity = 30, CreatedAtUtc = now };
        var aiden = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, RoomId = room.Id, FirstName = "Aiden", LastName = "Murray",
            DateOfBirth = new DateOnly(2020, 9, 30), CreatedAtUtc = now,
        };
        var uncle = new Contact { Id = Guid.NewGuid(), OrganisationId = id, FullName = "Colin Murray", CreatedAtUtc = now };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(new Organisation { Id = id, Name = name, CreatedAtUtc = now }, centre, room, aiden, uncle, new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = id, ChildId = aiden.Id, ContactId = uncle.Id, Relationship = "Uncle", Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now,
        });
        await db.SaveChangesAsync();
        return new Place(id, centre.Id, room.Id, aiden.Id, uncle.Id, new Clock(now));
    }

    private LeavingPermissionService Permissions(Place place, ClaimsPrincipal? user = null)
    {
        user ??= place.Director;
        return new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, place.Clock);
    }

    private AttendanceService Attendance(Place place) =>
        new(new SignedInDatabase(fixture, place.Educator), new CurrentUser { User = place.Educator }, place.Clock);

    private static AttendanceInput Left(Place place, DateTimeOffset at, LeavingFor? leftFor, Guid? pickedUpBy = null) =>
        new(Guid.NewGuid(), place.Centre, AttendanceKind.ChildCheckedOut, at, ChildId: place.Aiden, PickedUpByContactId: pickedUpBy, LeftFor: leftFor);

    private static AttendanceInput Came(Place place, DateTimeOffset at) =>
        new(Guid.NewGuid(), place.Centre, AttendanceKind.ChildCheckedIn, at, ChildId: place.Aiden, RoomId: place.Room);

    [Fact]
    public async Task AChildLeavesForSchool_OnceAParentAllowedIt_UntilItEnds()
    {
        var place = await SavedPlaceAsync("Leaving for school");
        var (attendance, director) = (Attendance(place), Permissions(place));
        place.Clock.Now = At(8, 30);
        Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(Came(place, At(7, 20)))).Outcome);
        Assert.Equal(AttendanceResult.Refuse(NotForSchool), await attendance.RecordAsync(Left(place, At(8, 21), LeavingFor.School)));

        var empty = (await director.ForAsync(place.Aiden))!;
        Assert.Equal(("Aiden Murray", true, true, 0, 0), (empty.ChildName, empty.CanManage, empty.IsOffered, empty.Standing.Count, empty.History.Count));
        Assert.Equal(
            ["The time must be within the centre's opening hours, 7:00 AM to 6:00 PM.", "Enter who in the family said so, and how."],
            await director.AllowAsync(place.Aiden, LeavingFor.School, new(18, 30), null, " "));
        Assert.Empty(await director.AllowAsync(place.Aiden, LeavingFor.School, new(8, 20), " Ben walks with him ", " Beth Murray, by email "));

        // An educator reads it, and can't record one.
        var educator = Permissions(place, place.Educator);
        var seen = (await educator.ForAsync(place.Aiden))!;
        Assert.False(seen.CanManage);
        var standing = Assert.Single(seen.Standing);
        Assert.Equal(
            (LeavingFor.School, true, (TimeOnly?)new TimeOnly(8, 20), "Ben walks with him", "Beth Murray, by email", "Dana Director", At(8, 30)),
            (standing.LeavesFor, standing.IsGiven, standing.LeavesAt, standing.How, standing.GivenBy, standing.RecordedByName, standing.RecordedAtUtc));
        Assert.Equal([LeavingPermissionService.NotAllowed], await educator.AllowAsync(place.Aiden, LeavingFor.Home, new(16, 0), null, "Beth Murray"));
        Assert.Equal([LeavingPermissionService.NotAllowed], await educator.EndAsync(place.Aiden, LeavingFor.School, "Beth Murray"));

        // Now he may go, once however often the tablet sends it, and not also with his uncle.
        var left = Left(place, At(8, 21), LeavingFor.School);
        Assert.Equal(AttendanceResult.Refuse("A child leaves with someone from the pickup list, or for school or on their own, not both."),
            await attendance.RecordAsync(Left(place, At(8, 21), LeavingFor.School, place.Uncle)));
        Assert.Equal(AttendanceResult.Refuse("Only a check-out says where the child went."), await attendance.RecordAsync(Came(place, At(8, 22)) with { LeftFor = LeavingFor.School }));
        Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(left)).Outcome);
        Assert.Equal(AttendanceOutcome.AlreadyStored, (await attendance.RecordAsync(left)).Outcome);
        Assert.Equal(AttendanceResult.Refuse("Another event was already stored with this id."), await attendance.RecordAsync(left with { LeftFor = null }));
        Assert.Equal(new ChildPresence(ChildStatus.CheckedOut, null, At(8, 21), LeavingFor.School), (await attendance.DayAsync(place.Centre, new DateOnly(2027, 1, 12))).Presence.Children[place.Aiden]);

        // He changes schools: the permission ends, once, and both rows stay.
        place.Clock.Now = At(16);
        Assert.Equal(["Enter who in the family said so, and how."], await director.EndAsync(place.Aiden, LeavingFor.School, null));
        Assert.Empty(await director.EndAsync(place.Aiden, LeavingFor.School, "Beth Murray, by phone"));
        Assert.Empty(await director.EndAsync(place.Aiden, LeavingFor.School, "Beth Murray, by phone"));
        var ended = (await director.ForAsync(place.Aiden))!;
        Assert.Empty(ended.Standing);
        Assert.Equal([(false, "Beth Murray, by phone"), (true, "Beth Murray, by email")], ended.History.Select(h => (h.IsGiven, h.GivenBy)));
        Assert.Equal(AttendanceResult.Refuse(NotForSchool), await attendance.RecordAsync(Left(place, At(16), LeavingFor.School)));
        // A tablet that had no connection sends what happened while it stood.
        Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(Left(place, At(8, 40), LeavingFor.School))).Outcome);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
        var audit = await db.AuditLog.Where(a => a.EntityType == "LeavingPermission" || a.EntityId == left.EventId.ToString()).OrderBy(a => a.Id).ToListAsync();
        Assert.Equal(
            [("Dana Director", "Leaving without a pickup person allowed: Aiden Murray"), ("Ben Carter", "Attendance: Aiden Murray left for school"), ("Dana Director", "Leaving without a pickup person ended: Aiden Murray")],
            audit.Select(a => (a.ActorName, AuditWords.Describe(a.EntityType, a.Action, a.Changes, "Aiden Murray").Summary)));
    }

    [Fact]
    public async Task AChildLeavesOnTheirOwn_FromTheTimeTheParentSet_AtTheCentre()
    {
        var place = await SavedPlaceAsync("Leaving alone");
        var attendance = Attendance(place);
        Assert.Empty(await Permissions(place).AllowAsync(place.Aiden, LeavingFor.Home, new(17, 30), null, "Beth Murray, on the enrolment form"));
        place.Clock.Now = At(18);
        await attendance.RecordAsync(Came(place, At(15, 20)));

        Assert.Equal(AttendanceResult.Refuse("Aiden Murray may leave on their own only from 5:30 PM."), await attendance.RecordAsync(Left(place, At(17, 29), LeavingFor.Home)));
        Assert.Equal(AttendanceResult.Refuse(NotForSchool), await attendance.RecordAsync(Left(place, At(17, 31), LeavingFor.School)));
        Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(Left(place, At(17, 31), LeavingFor.Home))).Outcome);
    }

    [Fact]
    public async Task TheDatabase_KeepsEachPermissionAsItWas_AndRefusesWhatDoesntFit()
    {
        var place = await SavedPlaceAsync("Leaving kept");
        Assert.Empty(await Permissions(place).AllowAsync(place.Aiden, LeavingFor.School, new(8, 20), null, "Beth Murray, by email"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
        var id = await db.LeavingPermissions.Select(p => p.Id).SingleAsync();
        foreach (var sql in new[] { "UPDATE LeavingPermissions SET LeavesAt = '07:00' WHERE Id = {0}", "DELETE FROM LeavingPermissions WHERE Id = {0}" })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, id));
            Assert.Equal(51000, error.Number);
        }

        LeavingPermission Row(bool isGiven, TimeOnly? at, string? how = null, string givenBy = "Beth Murray") => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, ChildId = place.Aiden, LeavesFor = LeavingFor.Home, IsGiven = isGiven,
            LeavesAt = at, How = how, GivenBy = givenBy, RecordedAtUtc = At(7), RecordedByName = "Test",
        };
        AttendanceEvent Event(AttendanceKind kind, Guid? pickedUpBy = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, Kind = kind, ChildId = place.Aiden,
            RoomId = kind == AttendanceKind.ChildCheckedIn ? place.Room : null, PickedUpByContactId = pickedUpBy, LeftFor = LeavingFor.School, OccurredAtUtc = At(8), ReceivedAtUtc = At(8),
        };
        foreach (var (wrong, constraint) in new (object, string)[]
        {
            (Row(true, null), "CK_LeavingPermissions_Shape"),
            (Row(false, new(17, 0)), "CK_LeavingPermissions_Shape"),
            (Row(false, null, "On the bus"), "CK_LeavingPermissions_Shape"),
            (Row(true, new(17, 0), givenBy: ""), "CK_LeavingPermissions_GivenBy"),
            (Event(AttendanceKind.ChildCheckedIn), "CK_AttendanceEvents_LeftFor"),
            (Event(AttendanceKind.ChildCheckedOut, place.Uncle), "CK_AttendanceEvents_LeftFor"),
        })
        {
            await using var other = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
            other.Add(wrong);
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
            Assert.Contains(constraint, error.InnerException!.Message);
        }
    }

    [Fact]
    public async Task AnotherOrganisation_SeesNoPermissions_AndCantAddOneHere()
    {
        var (place, other) = (await SavedPlaceAsync("Leaving guarded"), await SavedPlaceAsync("Leaving elsewhere"));
        Assert.Empty(await Permissions(place).AllowAsync(place.Aiden, LeavingFor.School, new(8, 20), null, "Beth Murray, by email"));

        var stranger = Permissions(other);
        Assert.Null(await stranger.ForAsync(place.Aiden));
        Assert.Equal([LeavingPermissionService.NotFound], await stranger.AllowAsync(place.Aiden, LeavingFor.Home, new(16, 0), null, "Outsider"));
        Assert.Equal([LeavingPermissionService.NotFound], await stranger.EndAsync(place.Aiden, LeavingFor.School, "Outsider"));
        // Nor a billing admin, or a director of another centre of the same organisation.
        foreach (var (role, centre) in new (Role, Guid?)[] { (Role.BillingAdmin, null), (Role.Director, other.Centre) })
        {
            Assert.Null(await Permissions(place, SignedInDatabase.Person(place.OrganisationId, role, centre)).ForAsync(place.Aiden));
        }

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.OrganisationId));
        Assert.Equal(0, await db.LeavingPermissions.IgnoreQueryFilters().CountAsync(p => p.ChildId == place.Aiden));
        db.LeavingPermissions.Add(new LeavingPermission
        {
            Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, ChildId = place.Aiden, LeavesFor = LeavingFor.Home, IsGiven = true,
            LeavesAt = new(7, 0), GivenBy = "Outsider", RecordedAtUtc = At(7), RecordedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }
}
