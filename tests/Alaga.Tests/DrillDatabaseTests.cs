using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Safety;
using Alaga.Web.Schedule;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.5, task 4: the drill log against SQL Server. The director records a fire drill
/// and a fire alarm test; the log lists them newest first, the fire drill counts for the month,
/// and each lands in the audit log. Records can't be changed or deleted. Educators, another
/// centre's director and another organisation can't see or add to the log.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class DrillDatabaseTests(AspireAppFixture fixture)
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    // Sunday, December 6, 2026, 10:00 AM in Toronto.
    private static readonly DateTimeOffset Now = TimesheetRules.UtcOf(new DateOnly(2026, 12, 6), new TimeOnly(10, 0), Toronto);

    /// <summary>A clock the test sets.</summary>
    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed record Place(Organisation Organisation, Centre Centre, Centre West);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now, TimeZoneId = "America/Toronto" };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now, TimeZoneId = "America/Toronto" };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west);
        await db.SaveChangesAsync();
        return new Place(organisation, centre, west);
    }

    private DrillService Drills(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new SettableTime(Now));

    private static ClaimsPrincipal Director(Place place) =>
        SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id, "Dana Director");

    [Fact]
    public async Task TheDirector_RecordsDrillsAndTests_AndTheLogKeepsThem()
    {
        var place = await SavedPlaceAsync("Drill log");
        var drills = Drills(Director(place));

        var empty = await drills.LogAsync(place.Centre.Id);
        Assert.Empty(empty!.Drills);
        Assert.Equal("Fire drill: none yet in December 2026; due by December 31.", empty.Statuses[0].Text);
        Assert.Equal(new DateOnly(2026, 12, 6), empty.Today);

        Assert.Equal(["It can't have been held in the future."],
            await drills.RecordAsync(place.Centre.Id, new DrillInput(SafetyDrillKind.FireDrill, new DateOnly(2026, 12, 7), new TimeOnly(9, 0), 2, 35, 24, 5, null)));
        Assert.Empty(await drills.RecordAsync(place.Centre.Id,
            new DrillInput(SafetyDrillKind.FireDrill, new DateOnly(2026, 12, 3), new TimeOnly(10, 15), 2, 35, 24, 5, " Busy Bees slow on the stairs. ")));
        // A test isn't timed or counted, whatever is typed.
        Assert.Empty(await drills.RecordAsync(place.Centre.Id,
            new DrillInput(SafetyDrillKind.FireAlarmTest, new DateOnly(2026, 12, 4), new TimeOnly(16, 0), 1, 0, 3, 2, null)));

        var log = await drills.LogAsync(place.Centre.Id);
        Assert.Equal(
            [
                (SafetyDrillKind.FireAlarmTest, (int?)null, (int?)null, (int?)null, (string?)null),
                (SafetyDrillKind.FireDrill, 155, 24, 5, "Busy Bees slow on the stairs."),
            ],
            log!.Drills.Select(d => (d.Kind, d.DurationSeconds, d.ChildrenCount, d.StaffCount, d.Notes)));
        Assert.Equal(TimesheetRules.UtcOf(new DateOnly(2026, 12, 3), new TimeOnly(10, 15), Toronto), log.Drills[1].HeldAtUtc);
        Assert.Equal("Dana Director", log.Drills[1].RecordedByName);
        Assert.Equal("Fire drill: done this month, December 3.", log.Statuses[0].Text);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var audit = await db.AuditLog.Where(e => e.EntityType == "SafetyDrill").ToListAsync();
        var summaries = audit.Select(e => AuditWords.Describe(e.EntityType, e.Action, e.Changes, null).Summary).ToList();
        Assert.Contains("Drill recorded: Fire drill", summaries);
        Assert.Contains("Drill recorded: Fire alarm system test", summaries);

        var drill = log.Drills[1].Id;
        foreach (var sql in new[]
        {
            "UPDATE SafetyDrills SET Notes = 'Changed' WHERE Id = {0}",
            "DELETE FROM SafetyDrills WHERE Id = {0}",
        })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, drill));
            Assert.Equal(51000, error.Number);
        }
    }

    [Fact]
    public async Task OnlyTheCentresManagers_SeeAndAddToTheLog()
    {
        var place = await SavedPlaceAsync("Drill log guarded");
        var other = await SavedPlaceAsync("Drill log elsewhere");
        var input = new DrillInput(SafetyDrillKind.FireDrill, new DateOnly(2026, 12, 3), new TimeOnly(10, 15), 2, 0, 20, 4, null);
        Assert.Empty(await Drills(Director(place)).RecordAsync(place.Centre.Id, input));
        foreach (var user in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Director, other.Centre.Id),
        })
        {
            var drills = Drills(user);
            Assert.Null(await drills.LogAsync(place.Centre.Id));
            Assert.Equal([DrillService.CentreNotFound], await drills.RecordAsync(place.Centre.Id, input));
        }

        await using var otherDb = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await otherDb.SafetyDrills.CountAsync(d => d.CentreId == place.Centre.Id));
        otherDb.SafetyDrills.Add(new SafetyDrill
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, Kind = SafetyDrillKind.FireDrill,
            HeldAtUtc = Now, RecordedAtUtc = Now, RecordedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => otherDb.SaveChangesAsync());
    }
}
