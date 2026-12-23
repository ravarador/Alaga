using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.4, task 1: children's usual weeks against SQL Server. The centre's managers record
/// one from a day; the week in force and the next one are told apart, earlier ones are kept, and
/// the database refuses to change or delete one; educators read it but can't record one; another
/// organisation sees none and can't add one.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ChildScheduleDatabaseTests(AspireAppFixture fixture)
{
    private sealed record Place(Organisation Organisation, Centre Centre, Child Ava);

    private static readonly TimeOnly Eight = new(8, 0);

    private static readonly TimeOnly HalfPastFour = new(16, 30);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now,
            OpensAt = new TimeOnly(7, 0), ClosesAt = new TimeOnly(18, 0),
        };
        var room = new Room { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees", AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now };
        var ava = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id, FirstName = "Ava", LastName = "Test",
            DateOfBirth = Today.AddMonths(-20), StartDate = Today.AddMonths(-2), CreatedAtUtc = now,
        };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, room, ava);
        await db.SaveChangesAsync();
        return new Place(organisation, centre, ava);
    }

    private ChildScheduleService Schedules(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System);

    private static ClaimsPrincipal Director(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Dana Director");

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);

    private static Dictionary<DayOfWeek, DayInput> Weekdays(TimeOnly arrives, TimeOnly leaves, params DayOfWeek[] off) =>
        UsualWeekRules.Week.ToDictionary(d => d, d => d is DayOfWeek.Saturday or DayOfWeek.Sunday || off.Contains(d)
            ? new DayInput(false, null, null)
            : new DayInput(true, arrives, leaves));

    [Fact]
    public async Task TheDirector_RecordsAWeek_AndALaterOne_AndBothAreKept()
    {
        var place = await SavedPlaceAsync("Usual week");
        var director = Schedules(Director(place));
        var empty = await director.ForAsync(place.Ava.Id);
        Assert.Equal(("Ava Test", true, (UsualWeekRow?)null), (empty!.ChildName, empty.CanManage, empty.Current));

        Assert.Equal(new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday" }.Select(d => $"On {d}, the times must be within the centre's opening hours, 7:00 AM to 6:00 PM."),
            await director.RecordAsync(place.Ava.Id, Today.AddMonths(-2), Weekdays(new TimeOnly(6, 30), HalfPastFour)));
        Assert.Empty(await director.RecordAsync(place.Ava.Id, Today.AddMonths(-2), Weekdays(Eight, HalfPastFour)));
        // From next month, not on Wednesdays.
        Assert.Empty(await director.RecordAsync(place.Ava.Id, Today.AddMonths(1), Weekdays(Eight, new TimeOnly(15, 0), DayOfWeek.Wednesday)));

        var week = await Schedules(SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id)).ForAsync(place.Ava.Id);
        Assert.False(week!.CanManage);
        Assert.Equal("Monday to Friday, 8:00 AM to 4:30 PM", UsualWeekRules.Describe(week.Current!.Days));
        Assert.Equal((Today.AddMonths(1), "Monday, Tuesday, Thursday and Friday, 8:00 AM to 3:00 PM"),
            (week.Next!.StartsOn, UsualWeekRules.Describe(week.Next.Days)));
        Assert.Equal(2, week.History.Count);
        Assert.All(week.History, w => Assert.Equal("Dana Director", w.RecordedByName));
    }

    [Fact]
    public async Task OnlyTheCentresManagers_RecordOne_AndTheDatabaseKeepsItAsItWas()
    {
        var place = await SavedPlaceAsync("Usual week kept");
        var educator = Schedules(SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id));
        Assert.Equal([ChildScheduleService.NotAllowed], await educator.RecordAsync(place.Ava.Id, Today, Weekdays(Eight, HalfPastFour)));
        Assert.Equal([ChildScheduleService.NotFound],
            await Schedules(SignedInDatabase.Person(place.Organisation.Id, Role.BillingAdmin, centreId: null)).RecordAsync(place.Ava.Id, Today, Weekdays(Eight, HalfPastFour)));

        Assert.Empty(await Schedules(Director(place)).RecordAsync(place.Ava.Id, Today, Weekdays(Eight, HalfPastFour, DayOfWeek.Friday)));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var row = await db.ChildSchedules.SingleAsync(s => s.ChildId == place.Ava.Id);
        Assert.Equal((Today, (TimeOnly?)Eight, (TimeOnly?)HalfPastFour, (TimeOnly?)null, (TimeOnly?)null),
            (row.StartsOn, row.MondayArrives, row.ThursdayLeaves, row.FridayArrives, row.SaturdayArrives));
        var audit = await db.AuditLog.SingleAsync(e => e.EntityType == "ChildSchedule" && e.EntityId == row.Id.ToString());
        Assert.Equal("Dana Director", audit.ActorName);
        var words = AuditWords.Describe(audit.EntityType, audit.Action, audit.Changes, "Ava Test");
        Assert.Equal("Usual week recorded: Ava Test", words.Summary);
        Assert.Equal("Monday to Thursday, 8:00 AM to 4:30 PM", words.Details[0]);
        foreach (var sql in new[] { "UPDATE ChildSchedules SET MondayLeaves = '17:00' WHERE Id = {0}", "DELETE FROM ChildSchedules WHERE Id = {0}" })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, row.Id));
            Assert.Equal(51000, error.Number);
        }
        // A day is either off, or arriving before leaving.
        foreach (var (arrives, leaves) in new (TimeOnly?, TimeOnly?)[] { (Eight, null), (HalfPastFour, Eight) })
        {
            await using var other = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
            other.ChildSchedules.Add(new ChildSchedule
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = place.Ava.Id, StartsOn = Today,
                TuesdayArrives = arrives, TuesdayLeaves = leaves, RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Test",
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task AWeekWithTwoVisitsADay_IsKeptWhole_AndTheDatabaseRefusesOneOutOfOrder()
    {
        // Alberta plan, task 19: before school and after it.
        var place = await SavedPlaceAsync("Usual week twice");
        var (school, after, home) = (new TimeOnly(8, 45), new TimeOnly(15, 15), new TimeOnly(17, 30));
        var days = Weekdays(Eight, school, DayOfWeek.Friday).ToDictionary(d => d.Key, d => d.Value.Comes ? d.Value with { Returns = after, LeavesAgain = home } : d.Value);
        Assert.Equal(["On Tuesday, enter both times of the second visit, or neither."],
            await Schedules(Director(place)).RecordAsync(place.Ava.Id, Today, new Dictionary<DayOfWeek, DayInput>(days) { [DayOfWeek.Tuesday] = new(true, Eight, school, after) }));
        Assert.Empty(await Schedules(Director(place)).RecordAsync(place.Ava.Id, Today, days));

        var week = (await Schedules(Director(place)).ForAsync(place.Ava.Id))!.Current!;
        Assert.Equal("Monday to Thursday, 8:00 AM to 8:45 AM and 3:15 PM to 5:30 PM", UsualWeekRules.Describe(week.Days));
        Assert.Equal(new ScheduleDay(DayOfWeek.Monday, Eight, school, after, home), week.On(DayOfWeek.Monday));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var audit = await db.AuditLog.SingleAsync(e => e.EntityType == "ChildSchedule");
        Assert.Equal("Monday to Thursday, 8:00 AM to 8:45 AM and 3:15 PM to 5:30 PM", AuditWords.Describe(audit.EntityType, audit.Action, audit.Changes, "Ava Test").Details[0]);

        // A second visit has both its times, after a first one.
        foreach (var (leaves, returns, again) in new (TimeOnly?, TimeOnly?, TimeOnly?)[] { (school, after, null), (school, null, home), (school, home, after), (home, after, home), (null, after, home) })
        {
            await using var other = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
            other.ChildSchedules.Add(new ChildSchedule
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = place.Ava.Id, StartsOn = Today, RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Test",
                TuesdayArrives = leaves is null ? null : Eight, TuesdayLeaves = leaves, TuesdayReturns = returns, TuesdayLeavesAgain = again,
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
            Assert.Contains("CK_ChildSchedules_TuesdayAgain", error.InnerException!.Message);
        }
    }

    [Fact]
    public async Task AnotherOrganisation_SeesNoWeeks_AndCantRecordOneHere()
    {
        var place = await SavedPlaceAsync("Usual week guarded");
        var other = await SavedPlaceAsync("Usual week elsewhere");
        Assert.Empty(await Schedules(Director(place)).RecordAsync(place.Ava.Id, Today, Weekdays(Eight, HalfPastFour)));

        Assert.Null(await Schedules(Director(other)).ForAsync(place.Ava.Id));
        Assert.Equal([ChildScheduleService.NotFound], await Schedules(Director(other)).RecordAsync(place.Ava.Id, Today, Weekdays(Eight, HalfPastFour)));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await db.ChildSchedules.CountAsync(s => s.ChildId == place.Ava.Id));
        db.ChildSchedules.Add(new ChildSchedule
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = place.Ava.Id, StartsOn = Today,
            MondayArrives = Eight, MondayLeaves = HalfPastFour, RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }
}
