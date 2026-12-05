using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Reports;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.3, task 1: daily report entries stored through <see cref="ReportService"/> in the
/// real SQL Server. A report opens at check-in; sending twice stores once; a correction replaces
/// an entry and a removal takes one out; entries are never changed or deleted; each kind carries
/// only what it needs; each organisation's reports stay apart; and every entry is in the audit log.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ReportDatabaseTests(AspireAppFixture fixture)
{
    private sealed record Place(Organisation Organisation, Centre Centre, Room BusyBees, Child Maya, Child Leo, Child Aria);

    /// <summary>A Wednesday in Toronto: 9:00 local is 14:00 UTC.</summary>
    private static readonly DateOnly Day = new(2026, 11, 18);

    private static DateTimeOffset At(int hour, int minute = 0) => new(2026, 11, 18, hour + 5, minute, 0, TimeSpan.Zero);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} centre", CreatedAtUtc = now };
        var busyBees = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
        };
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = busyBees.Id,
            FirstName = first, LastName = last, DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, busyBees, Child("Maya", "Santos"), Child("Leo", "Okafor"), Child("Aria", "Chen"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(place.Organisation, place.Centre, place.BusyBees, place.Maya, place.Leo, place.Aria);
        await db.SaveChangesAsync();
        return place;
    }

    private static ClaimsPrincipal Person(Place place, Role role, string? name = null) =>
        SignedInDatabase.Person(place.Organisation.Id, role, role == Role.Owner ? null : place.Centre.Id, name);

    private ReportService ReportsFor(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System);

    private async Task CheckInAsync(Place place, Child child, DateTimeOffset at)
    {
        var user = Person(place, Role.Educator);
        var attendance = new AttendanceService(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System);
        var result = await attendance.RecordAsync(new AttendanceInput(
            Guid.NewGuid(), place.Centre.Id, AttendanceKind.ChildCheckedIn, at, ChildId: child.Id, RoomId: place.BusyBees.Id));
        Assert.Equal(AttendanceOutcome.Stored, result.Outcome);
    }

    private static ReportEntryInput Nap(Place place, Child child, DateTimeOffset asleep, DateTimeOffset? woke, Guid? replaces = null) =>
        new(Guid.NewGuid(), place.Centre.Id, child.Id, ReportEntryKind.Nap, woke ?? asleep, ReplacesEntryId: replaces,
            StartedAtUtc: asleep, EndedAtUtc: woke);

    [Fact]
    public async Task EntriesForACheckedInChild_AreStored_AndTheReportListsThemInOrder_WithWhoRecordedThem()
    {
        var place = await SavedPlaceAsync("Reports stored");
        await CheckInAsync(place, place.Maya, At(8));
        var liam = Person(place, Role.Educator, "Liam Fraser");
        await using (var accounts = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            // The account behind the sign-in, whose name the report shows.
            var id = AlagaClaims.UserIdOf(liam)!.Value;
            accounts.Users.Add(new AlagaUser { Id = id, UserName = $"{id}@reports.test", DisplayName = "Liam Fraser", CreatedAtUtc = DateTimeOffset.UtcNow });
            await accounts.SaveChangesAsync();
        }
        var educator = ReportsFor(liam);

        var lunch = new ReportEntryInput(Guid.NewGuid(), place.Centre.Id, place.Maya.Id, ReportEntryKind.Meal, At(12, 10),
            Meal: MealKind.Lunch, Eaten: AmountEaten.Most, Text: "  Pasta with tomato sauce ");
        Assert.Equal(AttendanceOutcome.Stored, (await educator.RecordAsync(lunch)).Outcome);
        Assert.Equal(AttendanceOutcome.Stored, (await educator.RecordAsync(Nap(place, place.Maya, At(12, 45), At(14, 15)))).Outcome);
        Assert.Equal(AttendanceOutcome.Stored, (await educator.RecordAsync(new ReportEntryInput(
            Guid.NewGuid(), place.Centre.Id, place.Maya.Id, ReportEntryKind.Health, At(10), TemperatureC: 37.84m, Text: "Warm after outdoor play."))).Outcome);
        Assert.Equal(AttendanceOutcome.Stored, (await educator.RecordAsync(new ReportEntryInput(
            Guid.NewGuid(), place.Centre.Id, place.Maya.Id, ReportEntryKind.SupplyAlert, At(15), Supply: Supply.Diapers))).Outcome);

        var day = await educator.DayAsync(place.Centre.Id, Day);

        var report = Assert.Single(day.Reports);
        Assert.Equal((place.Maya.Id, "Maya Santos"), (report.ChildId, report.ChildName));
        Assert.Equal(
            [ReportEntryKind.Health, ReportEntryKind.Meal, ReportEntryKind.Nap, ReportEntryKind.SupplyAlert],
            report.Entries.Select(e => e.Kind));
        Assert.Equal("Pasta with tomato sauce", report.Entries[1].Text);
        Assert.Equal(37.8m, report.Entries[0].TemperatureC);
        Assert.All(report.Entries, e => Assert.Equal("Liam Fraser", e.RecordedBy));
    }

    [Fact]
    public async Task AReportOpensAtCheckIn_SoAChildNotCheckedInThatDay_HasNoneAndTakesNoEntries()
    {
        var place = await SavedPlaceAsync("Reports open at check-in");
        await CheckInAsync(place, place.Maya, At(8));
        // Leo was checked in the day before, not on the day.
        await CheckInAsync(place, place.Leo, At(8).AddDays(-1));
        var educator = ReportsFor(Person(place, Role.Educator));

        var result = await educator.RecordAsync(new ReportEntryInput(
            Guid.NewGuid(), place.Centre.Id, place.Leo.Id, ReportEntryKind.Mood, At(9), Mood: Mood.Happy));

        Assert.Equal(AttendanceResult.Refuse("Leo isn't checked in today, so their report isn't open yet."), result);
        var day = await educator.DayAsync(place.Centre.Id, Day);
        Assert.Equal([place.Maya.Id], day.Reports.Select(r => r.ChildId));
        Assert.Empty(day.Reports[0].Entries);
    }

    [Fact]
    public async Task ACheckInThatWasUndone_DoesntOpenAReport()
    {
        var place = await SavedPlaceAsync("Reports undone check-in");
        var user = Person(place, Role.Educator);
        var attendance = new AttendanceService(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System);
        var checkIn = new AttendanceInput(Guid.NewGuid(), place.Centre.Id, AttendanceKind.ChildCheckedIn, At(8), ChildId: place.Aria.Id, RoomId: place.BusyBees.Id);
        await attendance.RecordAsync(checkIn);
        await attendance.RecordAsync(new AttendanceInput(Guid.NewGuid(), place.Centre.Id, AttendanceKind.Undone, At(8, 1), UndoesEventId: checkIn.EventId));

        var reports = ReportsFor(user);
        var result = await reports.RecordAsync(new ReportEntryInput(
            Guid.NewGuid(), place.Centre.Id, place.Aria.Id, ReportEntryKind.Note, At(9), Text: "Hello"));

        Assert.Equal(AttendanceOutcome.Refused, result.Outcome);
        Assert.Empty((await reports.DayAsync(place.Centre.Id, Day)).Reports);
    }

    [Fact]
    public async Task SendingTwice_StoresOnce_AndTheSameIdWithOtherDetails_IsRefused()
    {
        var place = await SavedPlaceAsync("Reports twice");
        await CheckInAsync(place, place.Maya, At(8));
        var educator = ReportsFor(Person(place, Role.Educator));
        var nap = Nap(place, place.Maya, At(12, 45), At(14, 15));

        var first = await educator.RecordAsync(nap);
        var second = await educator.RecordAsync(nap);
        var again = nap with { EntryId = Guid.NewGuid() };
        var both = await Task.WhenAll(educator.RecordAsync(again), educator.RecordAsync(again));
        var changed = await educator.RecordAsync(nap with { EndedAtUtc = At(14, 30) });

        Assert.Equal((AttendanceOutcome.Stored, AttendanceOutcome.AlreadyStored), (first.Outcome, second.Outcome));
        Assert.Equal([AttendanceOutcome.Stored, AttendanceOutcome.AlreadyStored], both.Select(r => r.Outcome).Order());
        Assert.Equal(AttendanceResult.Refuse("Another entry was already stored with this id."), changed);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal(1, await db.ReportEntries.CountAsync(e => e.Id == nap.EntryId));
        Assert.Equal(1, await db.ReportEntries.CountAsync(e => e.Id == again.EntryId));
    }

    [Fact]
    public async Task NapsForSeveralChildren_ThenOneWakeTimeCorrected_AndAnEntryRemoved()
    {
        // The 1.3 checklist's first item, as entries: a nap for several children at once, then one
        // child's wake time changed. The correction is a new entry; the first one stays stored.
        var place = await SavedPlaceAsync("Reports corrected");
        foreach (var child in new[] { place.Maya, place.Leo, place.Aria })
        {
            await CheckInAsync(place, child, At(8));
        }
        var educator = ReportsFor(Person(place, Role.Educator));
        var naps = new[] { place.Maya, place.Leo, place.Aria }.Select(c => Nap(place, c, At(12, 45), At(14, 15))).ToList();
        foreach (var nap in naps)
        {
            Assert.Equal(AttendanceOutcome.Stored, (await educator.RecordAsync(nap)).Outcome);
        }

        var leosNap = naps[1];
        var corrected = Nap(place, place.Leo, At(12, 45), At(14, 40), replaces: leosNap.EntryId);
        Assert.Equal(AttendanceOutcome.Stored, (await educator.RecordAsync(corrected)).Outcome);
        var mistake = new ReportEntryInput(Guid.NewGuid(), place.Centre.Id, place.Aria.Id, ReportEntryKind.Drink, At(15), AmountMl: 120, Text: "milk");
        await educator.RecordAsync(mistake);
        Assert.Equal(AttendanceOutcome.Stored, (await educator.RecordAsync(new ReportEntryInput(
            Guid.NewGuid(), place.Centre.Id, place.Aria.Id, ReportEntryKind.Removed, At(15, 5), ReplacesEntryId: mistake.EntryId))).Outcome);

        var day = await educator.DayAsync(place.Centre.Id, Day);
        var byChild = day.Reports.ToDictionary(r => r.ChildId);
        Assert.Equal(At(14, 15), Assert.Single(byChild[place.Maya.Id].Entries).EndedAtUtc);
        var leo = Assert.Single(byChild[place.Leo.Id].Entries);
        Assert.Equal((corrected.EntryId, At(14, 40)), (leo.Id, leo.EndedAtUtc));
        Assert.Equal([ReportEntryKind.Nap], byChild[place.Aria.Id].Entries.Select(e => e.Kind));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.True(await db.ReportEntries.AnyAsync(e => e.Id == leosNap.EntryId), "The corrected entry stays stored.");
    }

    [Fact]
    public async Task ACorrection_MustBeTheSameChildsAndTheSameKind_AndARemovalCantBeCorrected()
    {
        var place = await SavedPlaceAsync("Reports wrong correction");
        await CheckInAsync(place, place.Maya, At(8));
        await CheckInAsync(place, place.Leo, At(8));
        var educator = ReportsFor(Person(place, Role.Educator));
        var nap = Nap(place, place.Maya, At(12, 45), At(14, 15));
        await educator.RecordAsync(nap);
        var removal = new ReportEntryInput(Guid.NewGuid(), place.Centre.Id, place.Maya.Id, ReportEntryKind.Removed, At(15), ReplacesEntryId: nap.EntryId);

        Assert.Equal(
            AttendanceResult.Refuse("A correction must be for the same child as the entry it changes."),
            await educator.RecordAsync(Nap(place, place.Leo, At(12, 45), At(14, 30), replaces: nap.EntryId)));
        Assert.Equal(
            AttendanceResult.Refuse("A correction must be the same kind of entry as the one it changes."),
            await educator.RecordAsync(new ReportEntryInput(Guid.NewGuid(), place.Centre.Id, place.Maya.Id, ReportEntryKind.Mood, At(15), ReplacesEntryId: nap.EntryId, Mood: Mood.Calm)));
        Assert.Equal(
            AttendanceResult.Refuse("The entry to change isn't stored at this centre yet."),
            await educator.RecordAsync(Nap(place, place.Maya, At(12, 45), At(14, 30), replaces: Guid.NewGuid())));
        Assert.Equal(AttendanceOutcome.Stored, (await educator.RecordAsync(removal)).Outcome);
        Assert.Equal(
            AttendanceResult.Refuse("A removal can't be changed. Record the entry again instead."),
            await educator.RecordAsync(Nap(place, place.Maya, At(12, 45), At(14, 30), replaces: removal.EntryId)));
    }

    [Fact]
    public async Task AnEntryOfTheWrongShape_OrFromTheFuture_IsRefused()
    {
        var place = await SavedPlaceAsync("Reports refused");
        await CheckInAsync(place, place.Maya, At(8));
        var educator = ReportsFor(Person(place, Role.Educator));

        Assert.Equal(
            AttendanceResult.Refuse("A meal needs which meal it was and how much was eaten."),
            await educator.RecordAsync(new ReportEntryInput(Guid.NewGuid(), place.Centre.Id, place.Maya.Id, ReportEntryKind.Meal, At(12), Meal: MealKind.Lunch)));
        Assert.Equal(
            AttendanceResult.Refuse("The child woke before they fell asleep. Check the times."),
            await educator.RecordAsync(Nap(place, place.Maya, At(14), At(13))));
        Assert.Equal(
            AttendanceResult.Refuse("The entry's time is later than now. Check the device's clock."),
            await educator.RecordAsync(new ReportEntryInput(Guid.NewGuid(), place.Centre.Id, place.Maya.Id, ReportEntryKind.Note, DateTimeOffset.UtcNow.AddHours(1), Text: "Later")));
        Assert.Equal(
            AttendanceResult.Refuse("That child isn't at this centre."),
            await educator.RecordAsync(new ReportEntryInput(Guid.NewGuid(), place.Centre.Id, Guid.NewGuid(), ReportEntryKind.Note, At(12), Text: "Who?")));
    }

    [Fact]
    public async Task Entries_AreNeverChangedOrDeleted_AndTheDatabaseRefusesAWrongShape()
    {
        var place = await SavedPlaceAsync("Reports append-only");
        await CheckInAsync(place, place.Maya, At(8));
        var educator = ReportsFor(Person(place, Role.Educator));
        var nap = Nap(place, place.Maya, At(12, 45), At(14, 15));
        await educator.RecordAsync(nap);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var update = await Assert.ThrowsAsync<SqlException>(() =>
            db.Database.ExecuteSqlAsync($"UPDATE ReportEntries SET EndedAtUtc = {At(15)} WHERE Id = {nap.EntryId}"));
        var delete = await Assert.ThrowsAsync<SqlException>(() =>
            db.Database.ExecuteSqlAsync($"DELETE FROM ReportEntries WHERE Id = {nap.EntryId}"));
        Assert.Contains("append-only", update.Message);
        Assert.Contains("append-only", delete.Message);

        // A nap with a mood, written past the service: the database's own check refuses it.
        db.ReportEntries.Add(new ReportEntry
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ChildId = place.Maya.Id,
            Kind = ReportEntryKind.Nap, StartedAtUtc = At(13), Mood = Mood.Tired, OccurredAtUtc = At(13), ReceivedAtUtc = At(13),
        });
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_ReportEntries_Shape", error.InnerException!.Message);
    }

    [Fact]
    public async Task EveryShapeTheRulesAccept_TheDatabaseAcceptsToo()
    {
        // The database's check and ReportEntryRules say the same thing: one entry of each kind,
        // with everything it may carry, written past the service.
        var place = await SavedPlaceAsync("Reports shapes");
        var nap = Guid.NewGuid();
        ReportEntry Entry(ReportEntryKind kind, Guid? id = null) => new()
        {
            Id = id ?? Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ChildId = place.Maya.Id,
            Kind = kind, OccurredAtUtc = At(15), ReceivedAtUtc = At(15),
        };
        var entries = new List<ReportEntry>
        {
            Entry(ReportEntryKind.Meal).With(e => { e.Meal = MealKind.Lunch; e.Eaten = AmountEaten.All; e.Text = "Pasta"; }),
            Entry(ReportEntryKind.Drink).With(e => { e.AmountMl = 2000; e.Text = "water"; }),
            Entry(ReportEntryKind.Nap, nap).With(e => { e.StartedAtUtc = At(13); e.EndedAtUtc = At(14); }),
            Entry(ReportEntryKind.Diaper).With(e => e.Bathroom = BathroomResult.Dry),
            Entry(ReportEntryKind.Toilet).With(e => e.Bathroom = BathroomResult.Accident),
            Entry(ReportEntryKind.Mood).With(e => e.Mood = Mood.Upset),
            Entry(ReportEntryKind.Activity).With(e => e.Text = "Blocks"),
            Entry(ReportEntryKind.Health).With(e => { e.TemperatureC = 38.2m; e.Text = "Warm"; }),
            Entry(ReportEntryKind.Note).With(e => e.Text = "Hello"),
            Entry(ReportEntryKind.SupplyAlert).With(e => { e.Supply = Supply.Other; e.Text = "sun hat"; }),
            Entry(ReportEntryKind.SleepCheck).With(e => e.Position = SleepPosition.Back),
            Entry(ReportEntryKind.SleepCheck),
        };
        Assert.All(entries, e => Assert.Null(ReportEntryRules.Check(e.ToRecord())));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        db.ReportEntries.AddRange(entries);
        await db.SaveChangesAsync();
        var removal = Entry(ReportEntryKind.Removed).With(e => e.ReplacesEntryId = nap);
        Assert.Null(ReportEntryRules.Check(removal.ToRecord()));
        db.ReportEntries.Add(removal);
        await db.SaveChangesAsync();

        Assert.Equal(13, await db.ReportEntries.CountAsync(e => e.ChildId == place.Maya.Id));
    }

    [Fact]
    public async Task AnotherOrganisation_CantRecordOrReadTheReports_AndTheDatabaseKeepsThemApart()
    {
        var place = await SavedPlaceAsync("Reports ours");
        var other = await SavedPlaceAsync("Reports theirs");
        await CheckInAsync(place, place.Maya, At(8));
        await ReportsFor(Person(place, Role.Educator)).RecordAsync(Nap(place, place.Maya, At(12, 45), At(14, 15)));
        var outsider = ReportsFor(Person(other, Role.Director));

        Assert.Equal(
            AttendanceResult.Refuse("You can't record daily reports at this centre."),
            await outsider.RecordAsync(Nap(place, place.Maya, At(13), At(14))));
        await Assert.ThrowsAsync<AttendanceRefusedException>(() => outsider.DayAsync(place.Centre.Id, Day));
        // A parent sees children only on their own pages (1.1), not the centre's reports.
        await Assert.ThrowsAsync<AttendanceRefusedException>(() => ReportsFor(Person(place, Role.Parent)).DayAsync(place.Centre.Id, Day));

        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await theirs.ReportEntries.IgnoreQueryFilters().CountAsync(e => e.ChildId == place.Maya.Id));
    }

    [Fact]
    public async Task EachEntry_IsInTheAuditLog_InWords()
    {
        var place = await SavedPlaceAsync("Reports audited");
        await CheckInAsync(place, place.Maya, At(8));
        var director = Person(place, Role.Director, "Dana Director");
        var reports = ReportsFor(director);
        var nap = Nap(place, place.Maya, At(12, 45), At(14, 15));
        await reports.RecordAsync(nap);
        await reports.RecordAsync(Nap(place, place.Maya, At(12, 45), At(14, 40), replaces: nap.EntryId));

        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, director), new CurrentUser { User = director }).PageAsync(null);

        var entries = lines.Where(e => e.Summary.StartsWith("Daily report:", StringComparison.Ordinal)).ToList();
        Assert.Equal(["Daily report: Maya Santos, nap corrected", "Daily report: Maya Santos, nap"], entries.Select(e => e.Summary));
        Assert.Contains("Entry: Napped 12:45 PM to 2:15 PM (1 h 30 min).", entries[1].Details);
        Assert.All(entries, e => Assert.Equal("Dana Director", e.Who));
    }
}

internal static class ReportEntryExtensions
{
    public static ReportEntry With(this ReportEntry entry, Action<ReportEntry> change)
    {
        change(entry);
        return entry;
    }
}
