using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Reports;
using Alaga.Web.Setup;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.6, task 3: sleep checks against SQL Server. A room's interval comes from the
/// centre's own sleep policy and is saved, shown, refused outside 5 to 120 minutes by the service
/// and the database, and kept to the room's organisation. A sleep check is a daily report entry:
/// an infant's says how they lay, a toddler's may; neither goes to the family. QA BUG-008: a check
/// is never simply removed; it is corrected, or taken out as logged by mistake, on its own day and
/// with a reason, which the audit log shows.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class SleepCheckDatabaseTests(AspireAppFixture fixture)
{
    /// <summary>A Wednesday in Toronto: 9:00 local is 14:00 UTC.</summary>
    private static readonly DateOnly Day = new(2026, 11, 18);

    private static DateTimeOffset At(int hour, int minute = 0) => new(2026, 11, 18, hour + 5, minute, 0, TimeSpan.Zero);

    private sealed record Place(Organisation Organisation, Centre Centre, Room Infants, Room Toddlers, Child Maya, Child Leo);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} centre", CreatedAtUtc = now };
        Room Room(string roomName, AgeGroup ageGroup, int? sleepChecks) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = roomName,
            AgeGroup = ageGroup, LicensedCapacity = 10, SleepCheckMinutes = sleepChecks, CreatedAtUtc = now,
        };
        var infants = Room("Little Sprouts", AgeGroup.Infant, 15);
        var toddlers = Room("Busy Bees", AgeGroup.Toddler, null);
        Child Child(string first, string last, Room room, DateOnly born) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = born, CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, infants, toddlers,
            Child("Maya", "Santos", infants, new DateOnly(2026, 3, 2)), Child("Leo", "Okafor", toddlers, new DateOnly(2024, 9, 14)));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(place.Organisation, place.Centre, place.Infants, place.Toddlers, place.Maya, place.Leo);
        await db.SaveChangesAsync();
        return place;
    }

    private static ClaimsPrincipal Person(Place place, Role role, string? name = null) =>
        SignedInDatabase.Person(place.Organisation.Id, role, role == Role.Owner ? null : place.Centre.Id, name);

    private SetupService SetupFor(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, OfferedProvinces.Default);

    private ReportService ReportsFor(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System);

    private async Task CheckInAsync(Place place, Child child, Room room, DateTimeOffset? at = null)
    {
        var user = Person(place, Role.Educator);
        var attendance = new AttendanceService(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System);
        Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(new AttendanceInput(
            Guid.NewGuid(), place.Centre.Id, AttendanceKind.ChildCheckedIn, at ?? At(8), ChildId: child.Id, RoomId: room.Id))).Outcome);
    }

    private static ReportEntryInput Check(Place place, Child child, DateTimeOffset at, SleepPosition? position) =>
        new(Guid.NewGuid(), place.Centre.Id, child.Id, ReportEntryKind.SleepCheck, at, Position: position);

    [Fact]
    public async Task ARoomsInterval_IsSavedAndShown_RefusedOutside5To120_AndAudited()
    {
        var place = await SavedPlaceAsync("Sleep check rooms");
        var director = Person(place, Role.Director, "Dana Director");
        var setup = SetupFor(director);

        var id = await setup.AddRoomAsync(place.Centre.Id, "Tiny Steps", AgeGroup.Infant, 10, sleepCheckMinutes: 30);
        var rooms = (await setup.LoadRoomsAsync()).Single(c => c.CentreId == place.Centre.Id).Rooms;
        Assert.Equal("Every 30 minutes", rooms.Single(r => r.Id == id).SleepCheckText);
        Assert.Equal("Every 15 minutes", rooms.Single(r => r.Id == place.Infants.Id).SleepCheckText);
        Assert.Null(rooms.Single(r => r.Id == place.Toddlers.Id).SleepCheckText);

        await setup.UpdateRoomAsync(place.Toddlers.Id, "Busy Bees", AgeGroup.Toddler, 10, sleepCheckMinutes: 120);
        await setup.UpdateRoomAsync(id, "Tiny Steps", AgeGroup.Infant, 10, sleepCheckMinutes: null);
        foreach (var wrong in new[] { 4, 121, 0, -15 })
        {
            var refused = await Assert.ThrowsAsync<SetupRefusedException>(() =>
                setup.UpdateRoomAsync(place.Infants.Id, "Little Sprouts", AgeGroup.Infant, 10, sleepCheckMinutes: wrong));
            Assert.Equal("Sleep checks are every 5 to 120 minutes, or leave it empty for none.", refused.Message);
        }
        await Assert.ThrowsAsync<SetupRefusedException>(() =>
            setup.AddRoomAsync(place.Centre.Id, "Too slow", AgeGroup.Infant, 10, sleepCheckMinutes: 180));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            Assert.Equal(
                [(place.Infants.Id, (int?)15), (place.Toddlers.Id, 120), (id, null)],
                (await db.Rooms.Where(r => r.CentreId == place.Centre.Id).Select(r => new { r.Id, r.SleepCheckMinutes }).ToListAsync())
                    .Select(r => (r.Id, r.SleepCheckMinutes)).OrderBy(r => r.Id == place.Infants.Id ? 0 : r.Id == place.Toddlers.Id ? 1 : 2));

            // Written past the service, the database's own check refuses it.
            var room = await db.Rooms.SingleAsync(r => r.Id == place.Infants.Id);
            room.SleepCheckMinutes = 200;
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains("CK_Rooms_SleepCheckMinutes", error.InnerException!.Message);
        }

        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, director), new CurrentUser { User = director }).PageAsync(null);
        var busyBees = lines.First(l => l.Summary == "Changed room Busy Bees");
        Assert.Contains("Sleep checks every (minutes): none → 120", busyBees.Details);
    }

    [Fact]
    public async Task AnotherOrganisation_CantSetARoomsInterval_OrRecordOrReadItsSleepChecks()
    {
        var place = await SavedPlaceAsync("Sleep checks ours");
        var other = await SavedPlaceAsync("Sleep checks theirs");
        await CheckInAsync(place, place.Maya, place.Infants);
        Assert.Equal(AttendanceOutcome.Stored,
            (await ReportsFor(Person(place, Role.Educator)).RecordAsync(Check(place, place.Maya, At(13), SleepPosition.Back))).Outcome);
        var outsider = Person(other, Role.Director);

        var refused = await Assert.ThrowsAsync<SetupRefusedException>(() =>
            SetupFor(outsider).UpdateRoomAsync(place.Infants.Id, "Little Sprouts", AgeGroup.Infant, 10, sleepCheckMinutes: 120));
        Assert.Equal("That room wasn't found.", refused.Message);
        Assert.DoesNotContain(await SetupFor(outsider).LoadRoomsAsync(), c => c.CentreId == place.Centre.Id);
        Assert.Equal(
            AttendanceResult.Refuse("You can't record daily reports at this centre."),
            await ReportsFor(outsider).RecordAsync(Check(place, place.Maya, At(13, 15), SleepPosition.Back)));

        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await theirs.ReportEntries.IgnoreQueryFilters().CountAsync(e => e.ChildId == place.Maya.Id));
        Assert.Null(await theirs.Rooms.IgnoreQueryFilters().SingleOrDefaultAsync(r => r.Id == place.Infants.Id));
        await using var ours = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal(15, (await ours.Rooms.SingleAsync(r => r.Id == place.Infants.Id)).SleepCheckMinutes);
    }

    [Fact]
    public async Task AnInfantsCheck_SaysHowTheyLay_AToddlersMay_AndBothAreStoredInTheReportAndAudited()
    {
        var place = await SavedPlaceAsync("Sleep checks stored");
        await CheckInAsync(place, place.Maya, place.Infants);
        await CheckInAsync(place, place.Leo, place.Toddlers);
        var director = Person(place, Role.Director, "Dana Director");
        var educator = ReportsFor(director);
        await educator.RecordAsync(new ReportEntryInput(Guid.NewGuid(), place.Centre.Id, place.Maya.Id, ReportEntryKind.Nap, At(13),
            StartedAtUtc: At(13)));

        Assert.Equal(
            AttendanceResult.Refuse("Say how Maya was lying: on their back, side or front."),
            await educator.RecordAsync(Check(place, place.Maya, At(13, 15), position: null)));
        Assert.Equal(AttendanceOutcome.Stored, (await educator.RecordAsync(Check(place, place.Maya, At(13, 15), SleepPosition.Back))).Outcome);
        Assert.Equal(AttendanceOutcome.Stored, (await educator.RecordAsync(Check(place, place.Maya, At(13, 30), SleepPosition.Side))).Outcome);
        Assert.Equal(AttendanceOutcome.Stored, (await educator.RecordAsync(Check(place, place.Leo, At(13, 20), position: null))).Outcome);
        Assert.Equal(AttendanceOutcome.Stored, (await educator.RecordAsync(Check(place, place.Leo, At(13, 50), SleepPosition.Front))).Outcome);
        // A check carries a position and nothing else.
        Assert.Equal(
            AttendanceResult.Refuse("A sleep check entry carries something it doesn't use."),
            await educator.RecordAsync(Check(place, place.Leo, At(14), null) with { Text = "Snoring" }));

        var day = await educator.DayAsync(place.Centre.Id, Day);
        var maya = day.Reports.Single(r => r.ChildId == place.Maya.Id).Entries;
        Assert.Equal(
            [(ReportEntryKind.Nap, (SleepPosition?)null), (ReportEntryKind.SleepCheck, SleepPosition.Back), (ReportEntryKind.SleepCheck, SleepPosition.Side)],
            maya.Select(e => (e.Kind, e.Position)));
        Assert.Equal(At(13, 30), SleepChecks.Due(maya, At(13, 40), 15)!.LastCheckUtc);
        var leo = day.Reports.Single(r => r.ChildId == place.Leo.Id).Entries;
        Assert.Equal([(SleepPosition?)null, SleepPosition.Front], leo.Select(e => e.Position));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            // A nap with a position, written past the service: the database's own check refuses it.
            db.ReportEntries.Add(new ReportEntry
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ChildId = place.Maya.Id,
                Kind = ReportEntryKind.Nap, StartedAtUtc = At(14), Position = SleepPosition.Back, OccurredAtUtc = At(14), ReceivedAtUtc = At(14),
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains("CK_ReportEntries_Shape", error.InnerException!.Message);
        }

        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, director), new CurrentUser { User = director }).PageAsync(null);
        var checks = lines.Where(l => l.Summary == "Daily report: Maya Santos, sleep check").ToList();
        Assert.Equal(2, checks.Count);
        Assert.Contains("Entry: Sleep check: on their side.", checks[0].Details);
        Assert.All(checks, c => Assert.Equal("Dana Director", c.Who));
    }
    [Fact]
    public async Task ASleepCheck_IsCorrectedOnlyTheSameDay_WithAReason_AndTheAuditLogShowsIt()
    {
        var place = await SavedPlaceAsync("Sleep checks corrected");
        await CheckInAsync(place, place.Maya, place.Infants);
        await CheckInAsync(place, place.Leo, place.Toddlers);
        var director = Person(place, Role.Director, "Dana Director");
        var reports = ReportsFor(director);
        await reports.RecordAsync(new ReportEntryInput(Guid.NewGuid(), place.Centre.Id, place.Maya.Id, ReportEntryKind.Nap, At(13), StartedAtUtc: At(13)));
        var mayaCheck = Check(place, place.Maya, At(13, 15), SleepPosition.Back);
        var leoCheck = Check(place, place.Leo, At(13, 20), position: null);
        var meal = new ReportEntryInput(Guid.NewGuid(), place.Centre.Id, place.Leo.Id, ReportEntryKind.Meal, At(12), Meal: MealKind.Lunch, Eaten: AmountEaten.All);
        foreach (var entry in new[] { mayaCheck, leoCheck, meal })
        {
            Assert.Equal(AttendanceOutcome.Stored, (await reports.RecordAsync(entry)).Outcome);
        }

        ReportEntryInput Correction(ReportEntryInput of, DateTimeOffset at, SleepPosition? position, string? reason) =>
            new(Guid.NewGuid(), place.Centre.Id, of.ChildId, ReportEntryKind.SleepCheck, at, of.EntryId, Text: reason, Position: position);
        ReportEntryInput Removal(ReportEntryInput of, DateTimeOffset at, string? reason) =>
            new(Guid.NewGuid(), place.Centre.Id, of.ChildId, ReportEntryKind.Removed, at, of.EntryId, Text: reason);

        // No reason, no correction; and a plain removal, as the tablet's old "Remove" sent, is refused.
        Assert.Equal(AttendanceResult.Refuse("Say why the sleep check is corrected."),
            await reports.RecordAsync(Correction(mayaCheck, At(13, 40), SleepPosition.Side, reason: null)));
        Assert.Equal(AttendanceResult.Refuse("Say why the sleep check is corrected."),
            await reports.RecordAsync(Removal(mayaCheck, At(13, 40), reason: null)));
        Assert.Equal(AttendanceResult.Refuse("The text is empty."),
            await reports.RecordAsync(Removal(leoCheck, At(13, 40), reason: "   ")));
        // An infant's correction still says how they lay.
        Assert.Equal(AttendanceResult.Refuse("Say how Maya was lying: on their back, side or front."),
            await reports.RecordAsync(Correction(mayaCheck, At(13, 40), position: null, "Wrong position")));
        // Other entries' removals carry no reason, as before.
        Assert.Equal(AttendanceResult.Refuse("A removal entry carries something it doesn't use."),
            await reports.RecordAsync(Removal(meal, At(13, 40), "Typo")));

        var corrected = Correction(mayaCheck, At(13, 40), SleepPosition.Side, "She was on her side; I pressed Back by mistake");
        Assert.Equal(AttendanceOutcome.Stored, (await reports.RecordAsync(corrected)).Outcome);
        Assert.Equal(AttendanceOutcome.Stored, (await reports.RecordAsync(Removal(leoCheck, At(13, 45), "Logged for Leo by mistake: it was Ava"))).Outcome);

        var day = await reports.DayAsync(place.Centre.Id, Day);
        var maya = day.Reports.Single(r => r.ChildId == place.Maya.Id).Entries.Where(e => e.Kind == ReportEntryKind.SleepCheck).ToList();
        var standing = Assert.Single(maya);
        Assert.Equal((corrected.EntryId, SleepPosition.Side, At(13, 15)), (standing.Id, standing.Position, standing.OccurredAtUtc));
        Assert.Equal("She was on her side; I pressed Back by mistake", standing.Text);
        Assert.DoesNotContain(day.Reports.Single(r => r.ChildId == place.Leo.Id).Entries, e => e.Kind == ReportEntryKind.SleepCheck);

        // The next day, the check (or its correction) stays as it is.
        var nextDay = At(8).AddDays(1);
        await CheckInAsync(place, place.Maya, place.Infants, nextDay);
        Assert.Equal(AttendanceResult.Refuse("A sleep check can be corrected only on the day it was made."),
            await reports.RecordAsync(Correction(corrected, nextDay.AddHours(1), SleepPosition.Back, "Changed my mind")));
        Assert.Equal(AttendanceResult.Refuse("A sleep check can be corrected only on the day it was made."),
            await reports.RecordAsync(Removal(corrected, nextDay.AddHours(1), "Changed my mind")));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            // A first check with text, written past the service: the database's own check refuses it.
            db.ReportEntries.Add(new ReportEntry
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ChildId = place.Leo.Id,
                Kind = ReportEntryKind.SleepCheck, Text = "Snoring", OccurredAtUtc = At(14), ReceivedAtUtc = At(14),
            });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains("CK_ReportEntries_Shape", error.InnerException!.Message);
        }

        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, director), new CurrentUser { User = director }).PageAsync(null);
        var correctedLine = Assert.Single(lines, l => l.Summary == "Daily report: Maya Santos, sleep check corrected");
        Assert.Contains("Entry: Sleep check: on their side.", correctedLine.Details);
        Assert.Contains("Reason: She was on her side; I pressed Back by mistake", correctedLine.Details);
        var removedLine = Assert.Single(lines, l => l.Summary == "Daily report: an entry for Leo Okafor removed");
        Assert.Contains("Reason: Logged for Leo by mistake: it was Ava", removedLine.Details);
        Assert.All([correctedLine, removedLine], l => Assert.Equal("Dana Director", l.Who));
    }
}
