using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Schedule;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.4, task 6: timesheets against SQL Server. The director sees a pay period's hours
/// from the punches against the shifts; adds a missed clock out and voids a wrong punch, each kept
/// beside the punches with its reason; the CSV says the same. Educators, another centre's director
/// and another organisation can't see or correct them; the database keeps corrections as they were.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class TimesheetDatabaseTests(AspireAppFixture fixture)
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private sealed record Place(Organisation Organisation, Centre Centre, Centre West, StaffMember Grace, StaffMember Liam);

    // A pay period in the past: Monday, November 2 to Sunday, November 15, 2026.
    private static readonly DateOnly From = new(2026, 11, 2);

    private static readonly DateOnly To = new(2026, 11, 15);

    private static DateTimeOffset At(DateOnly day, int hour, int minute = 0) => TimesheetRules.UtcOf(day, new TimeOnly(hour, minute), Toronto);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now };
        StaffMember Member(string fullName) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = fullName, Kind = StaffKind.Employee,
            StartDate = new DateOnly(2024, 1, 8), CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, west, Member("Grace Mensah"), Member("Liam Fraser"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west, place.Grace, place.Liam);
        TimePunch Punch(StaffMember member, TimePunchKind kind, DateTimeOffset at) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, StaffMemberId = member.Id, Kind = kind, AtUtc = at, RecordedByName = member.FullName,
        };
        // Grace: Monday whole with a break; Tuesday's clock out missed. Liam: Monday, and a stray clock in on the Sunday before the period.
        db.TimePunches.AddRange(
            Punch(place.Grace, TimePunchKind.ClockIn, At(From, 7, 0)),
            Punch(place.Grace, TimePunchKind.BreakStart, At(From, 11, 30)),
            Punch(place.Grace, TimePunchKind.BreakEnd, At(From, 12, 0)),
            Punch(place.Grace, TimePunchKind.ClockOut, At(From, 15, 0)),
            Punch(place.Grace, TimePunchKind.ClockIn, At(From.AddDays(1), 7, 0)),
            Punch(place.Liam, TimePunchKind.ClockIn, At(From.AddDays(-1), 9, 0)),
            Punch(place.Liam, TimePunchKind.ClockIn, At(From, 9, 0)),
            Punch(place.Liam, TimePunchKind.ClockOut, At(From, 13, 0)));
        // Shifts: Grace on Monday and Tuesday, 7:00 to 3:00 with 30 minutes' break.
        foreach (var day in new[] { From, From.AddDays(1) })
        {
            db.StaffShifts.Add(new StaffShift
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, StaffMemberId = place.Grace.Id, Day = day,
                StartsAt = new TimeOnly(7, 0), EndsAt = new TimeOnly(15, 0), BreakMinutes = 30, PlannedAtUtc = now, PlannedByName = "Dana Director",
            });
        }
        await db.SaveChangesAsync();
        return place;
    }

    private TimesheetService Sheets(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System);

    private static ClaimsPrincipal Director(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id, "Dana Director");

    [Fact]
    public async Task TheDirector_SeesThePeriodsHours_AndCorrectsTheMissedClockOut()
    {
        var place = await SavedPlaceAsync("Timesheet period");
        var director = Sheets(Director(place));
        var sheet = await director.SheetAsync(place.Centre.Id, From, To);
        Assert.Equal(["Grace Mensah", "Liam Fraser"], sheet!.Staff.Select(s => s.FullName));
        var grace = sheet.Staff[0];
        Assert.Equal((450, 900, 1), (grace.WorkedMinutes, grace.ScheduledMinutes, grace.ProblemCount));
        Assert.Equal(["Clocked in at 7:00 AM with no clock out: not counted."], grace.Days[1].Problems);
        // Liam's stray clock in is the day before the period: it doesn't show, and his Monday stands.
        var liam = sheet.Staff[1];
        Assert.Equal([From], liam.Days.Select(d => d.Day));
        Assert.Equal((240, 0), (liam.WorkedMinutes, liam.ProblemCount));

        // A period that's too long, or the wrong way round, isn't shown.
        Assert.Null(await director.SheetAsync(place.Centre.Id, From, From.AddDays(31)));
        Assert.Null(await director.SheetAsync(place.Centre.Id, To, From));

        // The missed clock out is added; a wrong break is voided.
        Assert.Equal(["Say why."], await director.AddPunchAsync(place.Centre.Id, place.Grace.Id, new(TimePunchKind.ClockOut, From.AddDays(1), new TimeOnly(15, 0), "")));
        Assert.Empty(await director.AddPunchAsync(place.Centre.Id, place.Grace.Id, new(TimePunchKind.ClockOut, From.AddDays(1), new TimeOnly(15, 0), " Forgot to clock out ")));
        var breakStart = grace.Punches.Single(p => p.Kind == TimePunchKind.BreakStart);
        var breakEnd = grace.Punches.Single(p => p.Kind == TimePunchKind.BreakEnd);
        Assert.Equal(["Say why."], await director.VoidAsync(place.Centre.Id, place.Grace.Id, breakStart.Id, null));
        Assert.Empty(await director.VoidAsync(place.Centre.Id, place.Grace.Id, breakStart.Id, "No break taken"));
        Assert.Empty(await director.VoidAsync(place.Centre.Id, place.Grace.Id, breakEnd.Id, "No break taken"));
        Assert.Equal([TimesheetService.AlreadyVoided], await director.VoidAsync(place.Centre.Id, place.Grace.Id, breakEnd.Id, "Again"));
        // Liam's punch isn't Grace's, and a made-up id isn't a punch.
        Assert.Equal([TimesheetService.PunchNotFound], await director.VoidAsync(place.Centre.Id, place.Grace.Id, liam.Punches[0].Id, "x"));
        Assert.Equal([TimesheetService.PunchNotFound], await director.VoidAsync(place.Centre.Id, place.Grace.Id, Guid.NewGuid(), "x"));

        grace = (await director.SheetAsync(place.Centre.Id, From, To))!.Staff[0];
        Assert.Equal((960, 0), (grace.WorkedMinutes, grace.ProblemCount));
        // Both days now count 8 hours, and say they were corrected.
        Assert.Equal([(480, true), (480, true)], grace.Days.Select(d => (d.WorkedMinutes, d.Corrected)));
        Assert.Equal(
            [
                (TimePunchKind.ClockIn, false, false, null),
                (TimePunchKind.BreakStart, false, true, "No break taken"),
                (TimePunchKind.BreakEnd, false, true, "No break taken"),
                (TimePunchKind.ClockOut, false, false, null),
                (TimePunchKind.ClockIn, false, false, null),
                (TimePunchKind.ClockOut, true, false, "Forgot to clock out"),
            ],
            grace.Punches.Select(p => (p.Kind, p.Added, p.Voided, p.Note)));

        var csv = TimesheetRules.Csv((await director.SheetAsync(place.Centre.Id, From, To))!);
        Assert.Contains("Grace Mensah,2026-11-02,7.50,8.00,7:00 AM,3:00 PM,0,Yes,\r\n", csv, StringComparison.Ordinal);
        Assert.Contains("Grace Mensah,2026-11-03,7.50,8.00,7:00 AM,3:00 PM,0,Yes,\r\n", csv, StringComparison.Ordinal);
        Assert.Contains("Liam Fraser,2026-11-02,0.00,4.00,9:00 AM,1:00 PM,0,No,\r\n", csv, StringComparison.Ordinal);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var corrections = await db.TimePunchCorrections.Where(c => c.StaffMemberId == place.Grace.Id).OrderBy(c => c.CorrectedAtUtc).ToListAsync();
        Assert.Equal(3, corrections.Count);
        Assert.Equal(("Forgot to clock out", "Dana Director"), (corrections[0].Reason, corrections[0].CorrectedByName));
        var audit = await db.AuditLog.Where(e => e.EntityType == "TimePunchCorrection").ToListAsync();
        Assert.Equal(["Punch added: Grace Mensah", "Punch voided: Grace Mensah", "Punch voided: Grace Mensah"],
            audit.Select(e => AuditWords.Describe(e.EntityType, e.Action, e.Changes, "Grace Mensah").Summary).Order(StringComparer.Ordinal));
        foreach (var sql in new[] { "UPDATE TimePunchCorrections SET Reason = 'Changed' WHERE Id = {0}", "DELETE FROM TimePunchCorrections WHERE Id = {0}" })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, corrections[0].Id));
            Assert.Equal(51000, error.Number);
        }
    }

    [Fact]
    public async Task OnlyTheCentresManagers_SeeAndCorrectTimesheets()
    {
        var place = await SavedPlaceAsync("Timesheet guarded");
        var other = await SavedPlaceAsync("Timesheet elsewhere");
        foreach (var user in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Director, other.Centre.Id),
        })
        {
            var sheets = Sheets(user);
            Assert.Null(await sheets.SheetAsync(place.Centre.Id, From, To));
            Assert.Equal([TimesheetService.StaffNotFound],
                await sheets.AddPunchAsync(place.Centre.Id, place.Grace.Id, new(TimePunchKind.ClockOut, From, new TimeOnly(15, 0), "x")));
        }
        // Another centre's staff member can't be corrected through this one.
        Assert.Equal([TimesheetService.StaffNotFound],
            await Sheets(Director(place)).AddPunchAsync(place.Centre.Id, other.Grace.Id, new(TimePunchKind.ClockOut, From, new TimeOnly(15, 0), "x")));

        await using var otherDb = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await otherDb.TimePunchCorrections.CountAsync(c => c.CentreId == place.Centre.Id));
        otherDb.TimePunchCorrections.Add(new TimePunchCorrection
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, StaffMemberId = place.Grace.Id,
            Kind = TimePunchKind.ClockIn, AtUtc = At(From, 7, 0), Reason = "Outsider", CorrectedAtUtc = DateTimeOffset.UtcNow, CorrectedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => otherDb.SaveChangesAsync());
    }
}
