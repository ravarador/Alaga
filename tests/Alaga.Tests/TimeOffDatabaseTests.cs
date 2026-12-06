using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Planner;
using Alaga.Web.Schedule;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.4, task 5: time off against SQL Server. Grace asks on a tablet unlocked with her
/// PIN; a request sent twice is recorded once, and one overlapping hers is refused. The director
/// approves it once: it shows on the schedule, her shift that day is a gap the ratio check leaves
/// out, and no new shift goes on it. A declined request frees its days. Educators, another centre's
/// director and another organisation can't decide; the database refuses deletes and redecisions.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class TimeOffDatabaseTests(AspireAppFixture fixture)
{
    private sealed record Place(Organisation Organisation, Centre Centre, Centre West, ClassroomTablet Tablet, Room Bees, StaffMember Grace, StaffMember Liam);

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);

    private static DateOnly NextMonday => PlannerRules.MondayOf(Today).AddDays(7);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now };
        var tablet = new ClassroomTablet
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees tablet", SecretHash = new byte[32], RegisteredAtUtc = now,
        };
        var bees = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees", AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
        };
        StaffMember Member(string fullName) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = fullName, Kind = StaffKind.Employee,
            StartDate = new DateOnly(2024, 1, 8), PinHash = "not a real hash", CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, west, tablet, bees, Member("Grace Mensah"), Member("Liam Fraser"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west, tablet, bees, place.Grace, place.Liam);
        await db.SaveChangesAsync();
        return place;
    }

    private async Task<TimeOffService> TimeOffAsync(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user },
            new TabletService(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user },
                new PasswordHasher<StaffMember>(), TimeProvider.System),
            TimeProvider.System);

    private ScheduleService Schedule(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System);

    private static ClaimsPrincipal Unlocked(Place place, StaffMember member) =>
        TabletClaims.Principal(place.Organisation.Id, place.Centre.Id, place.Tablet.Id, place.Tablet.Name, member.Id, member.FullName);

    private static ClaimsPrincipal Director(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id, "Dana Director");

    /// <summary>Busy Bees from 10 to 11 AM that day, in the schedule's ratio check.</summary>
    private static HourCheck TenAm(ScheduleWeek week, DateOnly day) =>
        week.Checks.Single(c => c.Day == day).Rooms.Single().Hours.Single(h => h.From == new TimeOnly(10, 0));

    [Fact]
    public async Task Grace_AsksForTimeOff_TheDirectorApprovesIt_AndHerShiftThatDayIsAGap()
    {
        var place = await SavedPlaceAsync("Time off approved");
        var grace = await TimeOffAsync(Unlocked(place, place.Grace));
        var director = await TimeOffAsync(Director(place));
        var schedule = Schedule(Director(place));
        // Grace and Liam both work Busy Bees next Monday and Tuesday.
        foreach (var member in new[] { place.Grace, place.Liam })
        {
            foreach (var day in new[] { NextMonday, NextMonday.AddDays(1) })
            {
                Assert.Empty(await schedule.AddAsync(place.Centre.Id, new(member.Id, day, place.Bees.Id, new(7, 0), new(15, 0), 30)));
            }
        }

        var mine = await grace.MineAsync();
        Assert.Equal(("Grace Mensah", Today), (mine!.StaffName, mine.Today));
        Assert.Empty(mine.Requests);
        var requestId = Guid.NewGuid();
        Assert.Empty(await grace.RequestAsync(requestId, new(NextMonday, NextMonday, " Dentist ")));
        // Sent twice: recorded once.
        Assert.Empty(await grace.RequestAsync(requestId, new(NextMonday, NextMonday, " Dentist ")));
        Assert.Equal([$"You've already asked for {PlannerRules.Day(NextMonday)}."],
            await grace.RequestAsync(Guid.NewGuid(), new(NextMonday, NextMonday.AddDays(2), null)));
        var asked = Assert.Single((await grace.MineAsync())!.Requests);
        Assert.Equal((NextMonday, NextMonday, "Dentist", TimeOffState.Requested), (asked.FirstDay, asked.LastDay, asked.Note, asked.State));

        // The director sees it waiting, on any week; nothing is a gap yet.
        var week = await schedule.WeekAsync(place.Centre.Id, day: null);
        Assert.Equal([("Grace Mensah", NextMonday)], week!.Waiting.Select(r => (r.StaffName, r.FirstDay)));
        Assert.Equal([("Grace Mensah", NextMonday)], (await schedule.WeekAsync(place.Centre.Id, Today))!.Waiting.Select(r => (r.StaffName, r.FirstDay)));
        Assert.Empty(week.TimeOff);
        Assert.Empty(week.Gaps);
        Assert.Equal(2, TenAm(week, NextMonday).CountingStaff);

        Assert.Null(await director.DecideAsync(requestId, approve: true));
        Assert.Equal(TimeOffService.AlreadyDecided, await director.DecideAsync(requestId, approve: false));
        Assert.Equal(TimeOffState.Approved, Assert.Single((await grace.MineAsync())!.Requests).State);

        week = await schedule.WeekAsync(place.Centre.Id, day: null);
        Assert.Empty(week!.Waiting);
        Assert.Equal(["Grace Mensah"], week.TimeOff.Select(r => r.StaffName));
        Assert.True(week.IsOff(place.Grace.Id, NextMonday));
        Assert.False(week.IsOff(place.Grace.Id, NextMonday.AddDays(1)));
        Assert.False(week.IsOff(place.Liam.Id, NextMonday));
        Assert.Equal([(place.Grace.Id, NextMonday)], week.Gaps.Select(g => (g.StaffId, g.Day)));
        // The ratio check leaves her Monday shift out: Liam alone in Busy Bees. Tuesday is as planned.
        Assert.Equal(1, TenAm(week, NextMonday).CountingStaff);
        Assert.Equal(2, TenAm(week, NextMonday.AddDays(1)).CountingStaff);
        // No new shift goes on her time off.
        Assert.Equal([$"Grace Mensah has time off on {PlannerRules.Day(NextMonday)}."],
            await schedule.AddAsync(place.Centre.Id, new(place.Grace.Id, NextMonday, null, new(16, 0), new(17, 0), 0)));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var row = await db.TimeOffRequests.SingleAsync(r => r.Id == requestId);
        Assert.Equal((place.Grace.Id, place.Tablet.Id, "Grace Mensah", "Dana Director"), (row.StaffMemberId, row.TabletId, row.RequestedByName, row.DecidedByName));
        var audit = await db.AuditLog.Where(e => e.EntityType == "TimeOffRequest" && e.EntityId == requestId.ToString()).OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(["Time off requested: Grace Mensah", "Time off approved: Grace Mensah"],
            audit.Select(e => AuditWords.Describe(e.EntityType, e.Action, e.Changes, "Grace Mensah").Summary));
        Assert.Equal([PlannerRules.Day(NextMonday), "Note: Dentist"], AuditWords.Describe(audit[0].EntityType, audit[0].Action, audit[0].Changes, "Grace Mensah").Details);
        // Decided once, and kept.
        foreach (var sql in new[] { "UPDATE TimeOffRequests SET State = 'Declined' WHERE Id = {0}", "DELETE FROM TimeOffRequests WHERE Id = {0}" })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, requestId));
            Assert.Equal(51000, error.Number);
        }
    }

    [Fact]
    public async Task ADeclinedRequest_FreesItsDays_AndOnlyTheCentresManagersDecide()
    {
        var place = await SavedPlaceAsync("Time off declined");
        var other = await SavedPlaceAsync("Time off elsewhere");
        var grace = await TimeOffAsync(Unlocked(place, place.Grace));
        var requestId = Guid.NewGuid();
        Assert.Empty(await grace.RequestAsync(requestId, new(NextMonday, NextMonday.AddDays(4), null)));

        // An educator, another centre's director and another organisation's director can't decide.
        foreach (var user in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Director, other.Centre.Id),
        })
        {
            Assert.Equal(TimeOffService.RequestNotFound, await (await TimeOffAsync(user)).DecideAsync(requestId, approve: true));
        }
        // Someone signed in on the website isn't a tablet, so can't ask.
        Assert.Equal([TimeOffService.Locked], await (await TimeOffAsync(Director(place))).RequestAsync(Guid.NewGuid(), new(NextMonday, NextMonday, null)));
        Assert.Null(await (await TimeOffAsync(Director(place))).MineAsync());

        Assert.Null(await (await TimeOffAsync(Director(place))).DecideAsync(requestId, approve: false));
        var declined = Assert.Single((await grace.MineAsync())!.Requests);
        Assert.Equal(TimeOffState.Declined, declined.State);
        var week = await Schedule(Director(place)).WeekAsync(place.Centre.Id, day: null);
        Assert.Empty(week!.Waiting);
        Assert.Empty(week.TimeOff);
        // Its days are free to ask for again.
        Assert.Empty(await grace.RequestAsync(Guid.NewGuid(), new(NextMonday.AddDays(1), NextMonday.AddDays(1), null)));

        await using var otherDb = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await otherDb.TimeOffRequests.CountAsync(r => r.CentreId == place.Centre.Id));
        otherDb.TimeOffRequests.Add(new TimeOffRequest
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, StaffMemberId = place.Liam.Id,
            FirstDay = NextMonday, LastDay = NextMonday, RequestedAtUtc = DateTimeOffset.UtcNow, RequestedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => otherDb.SaveChangesAsync());
    }
}
