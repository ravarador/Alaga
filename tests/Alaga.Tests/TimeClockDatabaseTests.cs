using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Schedule;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.4, task 4: the time clock against SQL Server. Grace, on a tablet unlocked with her
/// PIN, clocks in, takes a break and clocks out; a punch sent twice is recorded once; a punch out of
/// turn is refused; the director sees who is on the clock. A revoked tablet can't punch, the
/// database keeps punches as they were, and another organisation sees none.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class TimeClockDatabaseTests(AspireAppFixture fixture)
{
    private sealed record Place(Organisation Organisation, Centre Centre, ClassroomTablet Tablet, StaffMember Grace, StaffMember Liam);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var tablet = new ClassroomTablet
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees tablet", SecretHash = new byte[32], RegisteredAtUtc = now,
        };
        StaffMember Member(string fullName) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = fullName, Kind = StaffKind.Employee,
            StartDate = new DateOnly(2024, 1, 8), PinHash = "not a real hash", CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, tablet, Member("Grace Mensah"), Member("Liam Fraser"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, tablet, place.Grace, place.Liam);
        await db.SaveChangesAsync();
        return place;
    }

    private async Task<TimeClockService> ClockAsync(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user },
            new TabletService(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user },
                new PasswordHasher<StaffMember>(), TimeProvider.System),
            TimeProvider.System);

    private static ClaimsPrincipal Unlocked(Place place, StaffMember member) =>
        TabletClaims.Principal(place.Organisation.Id, place.Centre.Id, place.Tablet.Id, place.Tablet.Name, member.Id, member.FullName);

    [Fact]
    public async Task Grace_ClocksIn_TakesABreak_AndClocksOut_AndTheDirectorSeesWhoIsIn()
    {
        var place = await SavedPlaceAsync("Time clock day");
        var grace = await ClockAsync(Unlocked(place, place.Grace));
        var director = await ClockAsync(SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id, "Dana Director"));
        Assert.Equal(ClockState.Out, (await grace.MineAsync())!.Status.State);
        Assert.Empty((await director.OnTheClockAsync(place.Centre.Id))!.Staff);

        var clockIn = Guid.NewGuid();
        Assert.Null(await grace.PunchAsync(clockIn, TimePunchKind.ClockIn));
        // Sent twice: recorded once.
        Assert.Null(await grace.PunchAsync(clockIn, TimePunchKind.ClockIn));
        Assert.Equal("You're already clocked in.", await grace.PunchAsync(Guid.NewGuid(), TimePunchKind.ClockIn));
        Assert.Equal([("Grace Mensah", ClockState.In)], (await director.OnTheClockAsync(place.Centre.Id))!.Staff.Select(s => (s.FullName, s.State)));

        Assert.Null(await grace.PunchAsync(Guid.NewGuid(), TimePunchKind.BreakStart));
        Assert.Equal("You're on a break: end it first.", await grace.PunchAsync(Guid.NewGuid(), TimePunchKind.ClockOut));
        Assert.Equal(ClockState.OnBreak, (await director.OnTheClockAsync(place.Centre.Id))!.Staff.Single().State);
        Assert.Null(await grace.PunchAsync(Guid.NewGuid(), TimePunchKind.BreakEnd));
        Assert.Null(await grace.PunchAsync(Guid.NewGuid(), TimePunchKind.ClockOut));

        var mine = await grace.MineAsync();
        Assert.Equal(("Grace Mensah", ClockState.Out), (mine!.StaffName, mine.Status.State));
        Assert.Equal([TimePunchKind.ClockIn, TimePunchKind.BreakStart, TimePunchKind.BreakEnd, TimePunchKind.ClockOut], mine.Today.Select(p => p.Kind));
        Assert.Empty((await director.OnTheClockAsync(place.Centre.Id))!.Staff);

        // Liam's clock is his own.
        Assert.Equal(ClockState.Out, (await (await ClockAsync(Unlocked(place, place.Liam))).MineAsync())!.Status.State);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var row = await db.TimePunches.SingleAsync(p => p.Id == clockIn);
        Assert.Equal((place.Grace.Id, place.Tablet.Id, "Grace Mensah"), (row.StaffMemberId, row.TabletId, row.RecordedByName));
        var audit = await db.AuditLog.SingleAsync(e => e.EntityType == "TimePunch" && e.EntityId == clockIn.ToString());
        // A tablet punch is signed by the person and the tablet, as every tablet change is.
        Assert.Equal("Grace Mensah on tablet Busy Bees tablet", audit.ActorName);
        Assert.Equal("Clocked in: Grace Mensah", AuditWords.Describe(audit.EntityType, audit.Action, audit.Changes, "Grace Mensah").Summary);
        foreach (var sql in new[] { "UPDATE TimePunches SET AtUtc = SYSDATETIMEOFFSET() WHERE Id = {0}", "DELETE FROM TimePunches WHERE Id = {0}" })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, clockIn));
            Assert.Equal(51000, error.Number);
        }
    }

    [Fact]
    public async Task ARevokedTablet_AnEducatorsSignIn_AndAnotherOrganisation_CantPunchOrSeeThem()
    {
        var place = await SavedPlaceAsync("Time clock guarded");
        var other = await SavedPlaceAsync("Time clock elsewhere");
        var grace = await ClockAsync(Unlocked(place, place.Grace));
        Assert.Null(await grace.PunchAsync(Guid.NewGuid(), TimePunchKind.ClockIn));

        // An educator signed in on the website isn't a tablet, and doesn't manage staff.
        var educator = await ClockAsync(SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id));
        Assert.Equal(TimeClockService.Locked, await educator.PunchAsync(Guid.NewGuid(), TimePunchKind.ClockOut));
        Assert.Null(await educator.OnTheClockAsync(place.Centre.Id));
        Assert.Null(await (await ClockAsync(SignedInDatabase.Person(other.Organisation.Id, Role.Director, centreId: null))).OnTheClockAsync(place.Centre.Id));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            var tablet = await db.ClassroomTablets.SingleAsync(t => t.Id == place.Tablet.Id);
            tablet.RevokedAtUtc = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        Assert.Equal(TimeClockService.Locked, await grace.PunchAsync(Guid.NewGuid(), TimePunchKind.ClockOut));
        Assert.Null(await grace.MineAsync());

        await using var otherDb = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await otherDb.TimePunches.CountAsync(p => p.CentreId == place.Centre.Id));
        otherDb.TimePunches.Add(new TimePunch
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, StaffMemberId = place.Liam.Id,
            Kind = TimePunchKind.ClockIn, AtUtc = DateTimeOffset.UtcNow, RecordedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => otherDb.SaveChangesAsync());
    }
}
