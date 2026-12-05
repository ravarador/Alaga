using System.Globalization;
using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Incidents;
using Alaga.Web.Photos;
using Alaga.Web.Reports;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.6, task 1: incident reports, against SQL Server. An unlocked tablet logs a report
/// about a child checked in that day, once however often it is sent; the tablet's day and the
/// child's record show it; only a director corrects it, and the audit log keeps what it said
/// before; nobody outside the centre reads it; another organisation sees and writes none.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class IncidentDatabaseTests(AspireAppFixture fixture)
{
    private const string Pin = "1357";
    private static readonly IPasswordHasher<StaffMember> Hasher = new PasswordHasher<StaffMember>();
    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private sealed record Place(Organisation Organisation, Centre Centre, Centre West, Room Room, Child Maya, Child Leo, StaffMember Grace);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} centre", CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now };
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
        };
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        var grace = new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = "Grace Mensah",
            Kind = StaffKind.Employee, CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, west, room, Child("Maya", "Santos"), Child("Leo", "Okafor"), grace);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west, room, place.Maya, place.Leo, grace);
        await db.SaveChangesAsync();
        return place;
    }

    private static ClaimsPrincipal Person(Place place, Role role, Guid? centreId = null, string? name = null) =>
        SignedInDatabase.Person(place.Organisation.Id, role, role is Role.Owner or Role.Parent ? null : centreId ?? place.Centre.Id, name);

    private IncidentService IncidentsFor(ClaimsPrincipal user, ClassroomChanges? changes = null) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, changes);

    /// <summary>A director registers a tablet at the centre and sets Grace's PIN; Grace unlocks it.</summary>
    private async Task<ClaimsPrincipal> UnlockedTabletAsync(Place place)
    {
        var director = SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Test director");
        var tablets = await TabletsForAsync(director);
        var credential = await tablets.RegisterAsync(place.Centre.Id, "Busy Bees tablet");
        await tablets.SetPinAsync(place.Grace.Id, Pin);
        var tablet = (await tablets.IdentifyAsync(credential))!;
        var unlocked = await tablets.UnlockAsync(tablet, place.Grace.Id, Pin);
        Assert.True(unlocked.Succeeded);
        return unlocked.Principal!;
    }

    private async Task<TabletService> TabletsForAsync(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, Hasher, TimeProvider.System);

    private async Task<ServerClassroomStore> TabletStoreAsync(ClaimsPrincipal tablet, ClassroomChanges? changes = null)
    {
        var database = new SignedInDatabase(fixture, tablet);
        var currentUser = new CurrentUser { User = tablet };
        return new ServerClassroomStore(
            database, currentUser, new AttendanceService(database, currentUser, TimeProvider.System, changes), await TabletsForAsync(tablet),
            changes, Links, new ReportService(database, currentUser, TimeProvider.System, changes),
            incidents: IncidentsFor(tablet, changes));
    }

    /// <summary>A tablet at the centre with Maya checked in; Leo isn't.</summary>
    private async Task<ServerClassroomStore> TabletWithMayaInAsync(Place place, ClassroomChanges? changes = null)
    {
        var store = await TabletStoreAsync(await UnlockedTabletAsync(place), changes);
        var checkIn = await store.SaveAsync(new ClassroomEntry(
            Guid.NewGuid(), AttendanceKind.ChildCheckedIn, DateTimeOffset.UtcNow, ChildId: place.Maya.Id, RoomId: place.Room.Id));
        Assert.True(checkIn.Saved, checkIn.Reason);
        return store;
    }

    private static IncidentRecord Fall(Guid childId, DateTimeOffset? at = null) => new(
        Guid.NewGuid(), childId, at ?? DateTimeOffset.UtcNow, "  Playground, by the slide ", "Slipped on the wet slide and fell. ",
        Injury: "Scraped left palm", FirstAid: "Washed and covered with a bandage", WhoWasTold: "Sam, the room lead");

    [Fact]
    public async Task ATabletLogsAReport_OnceHoweverOftenSent_AndTheDayAndTheChildsRecordShowIt()
    {
        var place = await SavedPlaceAsync("Incidents logged");
        var changes = new ClassroomChanges();
        var store = await TabletWithMayaInAsync(place, changes);
        // Other tablets are told, once: sending it again changes nothing.
        var told = 0;
        using var watching = changes.Watch(place.Centre.Id, () => { Interlocked.Increment(ref told); return Task.CompletedTask; });

        var fall = Fall(place.Maya.Id);
        Assert.True((await store.SaveIncidentAsync(fall)).Saved);
        Assert.True((await store.SaveIncidentAsync(fall)).Saved);
        for (var waited = 0; Volatile.Read(ref told) == 0 && waited < 50; waited++)
        {
            await Task.Delay(100);
        }
        await Task.Delay(300);
        Assert.Equal(1, Volatile.Read(ref told));
        Assert.Equal(
            ClassroomSaveResult.Refuse("Another incident report was already stored with this id."),
            await store.SaveIncidentAsync(fall with { WhatHappened = "Something else" }));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var stored = await db.Incidents.SingleAsync(i => i.ChildId == place.Maya.Id);
            Assert.Equal(fall.Id, stored.Id);
            Assert.Equal("Playground, by the slide", stored.Location);
            Assert.Equal("Slipped on the wet slide and fell.", stored.WhatHappened);
            Assert.Equal("Grace Mensah", stored.RecordedByName);
            Assert.Equal(place.Grace.Id, stored.RecordedByStaffMemberId);
            Assert.NotNull(stored.TabletId);
            Assert.Equal(place.Centre.Id, stored.CentreId);
            Assert.Equal(1, await db.AuditLog.CountAsync(a => a.EntityType == "Incident" && a.EntityId == fall.Id.ToString() && a.ActorName.Contains("Grace Mensah")));
        }

        // The tablet's day shows it, with who logged it.
        var day = await store.LoadDayAsync();
        var shown = Assert.Single(day.Incidents);
        Assert.Equal(IncidentRules.Tidy(fall) with { RecordedBy = "Grace Mensah" }, shown);

        // An educator at the centre reads it on the child's record, and can't correct it.
        var record = await IncidentsFor(Person(place, Role.Educator)).ForChildAsync(place.Maya.Id);
        Assert.NotNull(record);
        Assert.False(record.CanCorrect);
        var view = Assert.Single(record.Incidents);
        Assert.Equal(("Playground, by the slide", "Scraped left palm", "Washed and covered with a bandage", "Sam, the room lead", "Grace Mensah"),
            (view.Location, view.Injury, view.FirstAid, view.WhoWasTold, view.RecordedByName));
        Assert.Null(view.CorrectedAtUtc);
        Assert.Empty((await IncidentsFor(Person(place, Role.Educator)).ForChildAsync(place.Leo.Id))!.Incidents);
    }

    [Fact]
    public async Task AReport_IsRefused_ForAChildNotCheckedIn_ALaterTime_OrMissingParts()
    {
        var place = await SavedPlaceAsync("Incidents refused");
        var store = await TabletWithMayaInAsync(place);

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Toronto).DateTime);
        var leo = await store.SaveIncidentAsync(Fall(place.Leo.Id));
        Assert.False(leo.Saved);
        // The day named is the report's day at the centre: today, or tomorrow if midnight passed meanwhile.
        Assert.Contains(leo.Reason, new[] { today, today.AddDays(1) }
            .Select(d => $"Leo wasn't checked in on {d.ToString("MMMM d", CultureInfo.InvariantCulture)}, so the incident can't be logged for that day."));

        Assert.Equal(
            ClassroomSaveResult.Refuse("The incident's time is later than now. Check the time, or the device's clock."),
            await store.SaveIncidentAsync(Fall(place.Maya.Id, DateTimeOffset.UtcNow.AddMinutes(10))));
        Assert.Equal(
            ClassroomSaveResult.Refuse("Say what first aid was given for the injury, or write that none was needed."),
            await store.SaveIncidentAsync(Fall(place.Maya.Id) with { FirstAid = "  " }));
        Assert.Equal(ClassroomSaveResult.Refuse("Say where it happened."), await store.SaveIncidentAsync(Fall(place.Maya.Id) with { Location = " " }));
        Assert.Equal(
            ClassroomSaveResult.Refuse("That child isn't at this centre."),
            await store.SaveIncidentAsync(Fall(Guid.NewGuid())));

        // A parent, and an educator at another centre, can't log one; an educator at the centre can.
        Assert.Equal(IncidentService.CantLog, await IncidentsFor(Person(place, Role.Parent)).RecordAsync(place.Centre.Id, Fall(place.Maya.Id)));
        Assert.Equal(IncidentService.CantLog,
            await IncidentsFor(Person(place, Role.Educator, place.West.Id)).RecordAsync(place.Centre.Id, Fall(place.Maya.Id)));
        Assert.Null(await IncidentsFor(Person(place, Role.Educator, name: "Ola Educator")).RecordAsync(place.Centre.Id, Fall(place.Maya.Id) with { Injury = null, FirstAid = null }));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var stored = await db.Incidents.SingleAsync(i => i.CentreId == place.Centre.Id);
        Assert.Equal(("Ola Educator", null, null), (stored.RecordedByName, stored.Injury, stored.FirstAid));
        Assert.Null(stored.TabletId);
    }

    [Fact]
    public async Task OnlyADirector_CorrectsAReport_AndTheAuditLogKeepsWhatItSaidBefore()
    {
        var place = await SavedPlaceAsync("Incidents corrected");
        var store = await TabletWithMayaInAsync(place);
        var fall = Fall(place.Maya.Id, DateTimeOffset.UtcNow.AddSeconds(-1));
        Assert.True((await store.SaveIncidentAsync(fall)).Saved);

        var director = IncidentsFor(Person(place, Role.Director, name: "Dana Director"));
        var record = await director.ForChildAsync(place.Maya.Id);
        Assert.True(record!.CanCorrect);
        // The form shows the time to the minute: saving it unchanged changes nothing.
        var local = TimeZoneInfo.ConvertTime(fall.OccurredAtUtc, Toronto).DateTime;
        var shown = local.AddTicks(-(local.Ticks % TimeSpan.TicksPerMinute));
        var asShown = new IncidentCorrection(shown, fall.Location, fall.WhatHappened, fall.Injury, fall.FirstAid, fall.WhoWasTold);
        Assert.Null(await director.CorrectAsync(fall.Id, asShown));

        Assert.Equal(IncidentService.OnlyManagers, await IncidentsFor(Person(place, Role.Educator)).CorrectAsync(fall.Id, asShown with { Location = "Gym" }));
        Assert.Equal(IncidentService.NotFound, await IncidentsFor(Person(place, Role.Parent)).CorrectAsync(fall.Id, asShown with { Location = "Gym" }));
        Assert.Equal(IncidentService.NotFound, await IncidentsFor(Person(place, Role.Director, place.West.Id)).CorrectAsync(fall.Id, asShown with { Location = "Gym" }));
        Assert.Null(await IncidentsFor(Person(place, Role.Director, place.West.Id)).ForChildAsync(place.Maya.Id));
        Assert.Null(await IncidentsFor(Person(place, Role.Parent)).ForChildAsync(place.Maya.Id));
        Assert.Equal("Say what happened.", await director.CorrectAsync(fall.Id, asShown with { WhatHappened = " " }));
        Assert.Equal("The incident's time is later than now. Check the time, or the device's clock.",
            await director.CorrectAsync(fall.Id, asShown with { OccurredAtLocal = shown.AddHours(2) }));

        Assert.Null(await director.CorrectAsync(fall.Id, asShown with { Location = "Gym", Injury = null, FirstAid = null }));
        var corrected = Assert.Single((await director.ForChildAsync(place.Maya.Id))!.Incidents);
        Assert.Equal(("Gym", null, null, "Dana Director"), (corrected.Location, corrected.Injury, corrected.FirstAid, corrected.CorrectedByName));
        Assert.Equal(fall.OccurredAtUtc, corrected.OccurredAtUtc);
        Assert.NotNull(corrected.CorrectedAtUtc);
        Assert.Equal("Grace Mensah", corrected.RecordedByName);

        // A minute earlier: the time moves to that minute.
        Assert.Null(await director.CorrectAsync(fall.Id, asShown with { Location = "Gym", Injury = null, FirstAid = null, OccurredAtLocal = shown.AddMinutes(-1) }));
        var moved = Assert.Single((await director.ForChildAsync(place.Maya.Id))!.Incidents);
        Assert.Equal(TimeZoneInfo.ConvertTimeToUtc(shown.AddMinutes(-1), Toronto), moved.OccurredAtUtc.UtcDateTime);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var entries = await db.AuditLog.Where(a => a.EntityType == "Incident" && a.EntityId == fall.Id.ToString()).OrderBy(a => a.Id).ToListAsync();
        Assert.Equal([AuditAction.Added, AuditAction.Modified, AuditAction.Modified], entries.Select(e => e.Action));
        Assert.Contains("\"Location\":{\"old\":\"Playground, by the slide\",\"new\":\"Gym\"}", entries[1].Changes, StringComparison.Ordinal);
        Assert.Contains("Scraped left palm", entries[1].Changes, StringComparison.Ordinal);
        Assert.Equal("Dana Director", entries[1].ActorName);
    }

    [Fact]
    public async Task AnotherOrganisation_SeesAndWritesNoneOfTheIncidentReports()
    {
        var place = await SavedPlaceAsync("Incidents mine");
        var other = await SavedPlaceAsync("Incidents theirs");
        var store = await TabletWithMayaInAsync(place);
        var fall = Fall(place.Maya.Id);
        Assert.True((await store.SaveIncidentAsync(fall)).Saved);

        // Their director covers every centre of their own organisation, and none of ours.
        var theirDirector = IncidentsFor(SignedInDatabase.Person(other.Organisation.Id, Role.Director, centreId: null));
        Assert.Null(await theirDirector.ForChildAsync(place.Maya.Id));
        Assert.Equal(IncidentService.NotFound, await theirDirector.CorrectAsync(fall.Id,
            new IncidentCorrection(DateTime.Now, "Theirs", "Theirs", null, null, null)));
        Assert.Equal("That child isn't at this centre.", await theirDirector.RecordAsync(place.Centre.Id, Fall(place.Maya.Id)));
        // A tablet of theirs, unlocked, logs nothing about our child, and can't take our report's id.
        var theirTablet = await TabletWithMayaInAsync(other);
        Assert.Equal(ClassroomSaveResult.Refuse("That child isn't at this centre."), await theirTablet.SaveIncidentAsync(Fall(place.Maya.Id)));
        Assert.Equal(
            ClassroomSaveResult.Refuse("Another incident report was already stored with this id."),
            await theirTablet.SaveIncidentAsync(Fall(other.Maya.Id) with { Id = fall.Id }));
        Assert.Empty((await theirTablet.LoadDayAsync()).Incidents);

        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await theirs.Incidents.IgnoreQueryFilters().CountAsync(i => i.OrganisationId == place.Organisation.Id));
        theirs.Incidents.Add(new Incident
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ChildId = place.Maya.Id,
            OccurredAtUtc = DateTimeOffset.UtcNow, Location = "Outside", WhatHappened = "Planted", RecordedByName = "Outsider",
            RecordedAtUtc = DateTimeOffset.UtcNow,
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => theirs.SaveChangesAsync());
    }
}
