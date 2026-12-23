using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Shared.Children;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Alaga.Web.Reports;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.2, task 5: the web's classroom store against SQL Server. An unlocked tablet loads
/// only its own centre's day and saves entries under the tablet and staff member; sending twice
/// keeps one; a revoked tablet or removed PIN stops it at the next call; nothing from another
/// centre or organisation comes through.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ClassroomStoreDatabaseTests(AspireAppFixture fixture)
{
    private const string Pin = "2468";
    private static readonly IPasswordHasher<StaffMember> Hasher = new PasswordHasher<StaffMember>();

    private sealed record Place(
        Organisation Organisation, Centre Centre, Room BusyBees, Room TinySteps, Room Elsewhere,
        Child Maya, Child Leo, Child OtherCentreChild, Child OtherOrganisationChild,
        StaffMember Grace, StaffMember Sam, StaffMember Cook, StaffMember Left);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var otherOrganisation = new Organisation { Id = Guid.NewGuid(), Name = $"{name} other", CreatedAtUtc = now };
        Centre Centre(Organisation o, string centreName) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = o.Id, Name = centreName, CreatedAtUtc = now,
            OpensAt = new TimeOnly(7, 0), ClosesAt = new TimeOnly(18, 0),
        };
        var centre = Centre(organisation, $"{name} main");
        var west = Centre(organisation, $"{name} west");
        var elsewhereCentre = Centre(otherOrganisation, $"{name} elsewhere");
        Room Room(Centre at, string roomName, AgeGroup ageGroup, int capacity) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = at.OrganisationId, CentreId = at.Id, Name = roomName,
            AgeGroup = ageGroup, LicensedCapacity = capacity, CreatedAtUtc = now,
        };
        var busyBees = Room(centre, "Busy Bees", AgeGroup.Toddler, 15);
        busyBees.RestPeriodStartsAt = new TimeOnly(12, 30);
        busyBees.RestPeriodMinutes = 90;
        var tinySteps = Room(centre, "Tiny Steps", AgeGroup.Infant, 10);
        var westRoom = Room(west, "West room", AgeGroup.Preschool, 16);
        var elsewhereRoom = Room(elsewhereCentre, "Elsewhere room", AgeGroup.Toddler, 15);
        Child Child(Room room, string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = room.OrganisationId, CentreId = room.CentreId, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = new DateOnly(2025, 3, 14), CreatedAtUtc = now,
        };
        var maya = Child(busyBees, "Maya", "Santos");
        maya.HealthAlerts.Add(new HealthAlert
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, Kind = HealthAlertKind.Allergy, Name = "Peanuts",
            IsSevere = true, CreatedAtUtc = now,
        });
        var leo = Child(busyBees, "Leonardo", "Okafor");
        leo.PreferredName = "Leo";
        var westChild = Child(westRoom, "Ava", "Chen");
        var elsewhereChild = Child(elsewhereRoom, "Noah", "Martin");
        StaffMember Member(string fullName, StaffKind kind, StaffQualification qualification = StaffQualification.None, DateOnly? endDate = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = fullName,
            Kind = kind, Qualification = qualification, EndDate = endDate, CreatedAtUtc = now,
        };
        var place = new Place(
            organisation, centre, busyBees, tinySteps, elsewhereRoom, maya, leo, westChild, elsewhereChild,
            Member("Grace Mensah", StaffKind.Employee, StaffQualification.RegisteredEarlyChildhoodEducator),
            Member("Sam Rivera", StaffKind.Supervisor),
            Member("Pat Cook", StaffKind.Other),
            Member("Jordan Lee", StaffKind.Employee, endDate: new DateOnly(2025, 1, 31)));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, otherOrganisation, centre, west, elsewhereCentre, busyBees, tinySteps, westRoom, elsewhereRoom,
            maya, leo, westChild, elsewhereChild, place.Grace, place.Sam, place.Cook, place.Left);
        await db.SaveChangesAsync();
        return place;
    }

    private async Task<TabletService> TabletsForAsync(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, Hasher, TimeProvider.System);

    private static readonly PhotoLinks Photos = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    private async Task<ServerClassroomStore> StoreForAsync(ClaimsPrincipal user, ClassroomChanges? changes = null)
    {
        var database = new SignedInDatabase(fixture, user);
        var currentUser = new CurrentUser { User = user };
        return new ServerClassroomStore(
            database, currentUser, new AttendanceService(database, currentUser, TimeProvider.System, changes), await TabletsForAsync(user), changes, Photos,
            new ReportService(database, currentUser, TimeProvider.System, changes));
    }

    private sealed record Family(Contact Ana, Contact Ben, Contact Daniel, Contact LeosDad);

    /// <summary>Maya's pickup list: her mother may, a neighbour isn't on it, her father may not (court order). Leo's dad is linked to Leo only.</summary>
    private async Task<Family> AddFamilyAsync(Place place)
    {
        var now = DateTimeOffset.UtcNow;
        Contact Person(string name, Guid? photo = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, FullName = name, Phone = "416-555-0101",
            ProfilePhotoId = photo, CreatedAtUtc = now,
        };
        var family = new Family(Person("Ana Santos", Guid.NewGuid()), Person("Ben Okafor"), Person("Daniel Santos"), Person("Femi Okafor"));
        ChildContact Link(Child child, Contact contact, string relationship, PickupPermission pickup, bool guardian, string? note = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = child.Id, ContactId = contact.Id,
            Relationship = relationship, IsGuardian = guardian, Pickup = pickup, PickupNote = note, CreatedAtUtc = now,
        };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(family.Ana, family.Ben, family.Daniel, family.LeosDad,
            Link(place.Maya, family.Daniel, "Father", PickupPermission.MayNotPickUp, guardian: true, "Court order of March 3, 2026."),
            Link(place.Maya, family.Ben, "Neighbour", PickupPermission.NotOnPickupList, guardian: false),
            Link(place.Maya, family.Ana, "Mother", PickupPermission.MayPickUp, guardian: true),
            Link(place.Leo, family.LeosDad, "Father", PickupPermission.MayPickUp, guardian: true));
        await db.SaveChangesAsync();
        return family;
    }

    [Fact]
    public async Task TheDay_CarriesEachChildsPickupList_WithPhotoLinksMadeForTheTablet()
    {
        var place = await SavedPlaceAsync("Classroom pickup list");
        var family = await AddFamilyAsync(place);
        var (_, _, grace) = await UnlockedAsync(place);

        var maya = (await (await StoreForAsync(grace)).LoadDayAsync()).Children.Single(c => c.Id == place.Maya.Id);

        Assert.Equal(
            [("Ana Santos", "Mother", PickupStatus.MayPickUp, (string?)null),
             ("Ben Okafor", "Neighbour", PickupStatus.NotOnPickupList, null),
             ("Daniel Santos", "Father", PickupStatus.MayNotPickUp, "Court order of March 3, 2026.")],
            maya.PickupList.Select(p => (p.Name, p.Relationship, p.Status, p.Note)));
        Assert.Equal(["Daniel Santos"], maya.MayNotPickUp);
        // Only Ana has a photo; its link works for this tablet and nobody else.
        var link = maya.PickupList[0].PhotoUrl!;
        Assert.Null(maya.PickupList[1].PhotoUrl);
        Assert.Equal(family.Ana.ProfilePhotoId, Photos.ReadFor(link["app/photos/".Length..], grace)!.PhotoId);
        Assert.Null(Photos.ReadFor(link["app/photos/".Length..], SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id)));
    }

    [Fact]
    public async Task ACheckOut_IsReleasedOnlyToSomeoneOnThePickupList()
    {
        // 1.2 checklist: "the restricted guardian is blocked". The server blocks it too, whatever the device sends.
        var place = await SavedPlaceAsync("Classroom release");
        var family = await AddFamilyAsync(place);
        var (_, _, grace) = await UnlockedAsync(place);
        var store = await StoreForAsync(grace);
        await store.SaveAsync(new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, RecentTimes.MinutesAgo(1), ChildId: place.Maya.Id, RoomId: place.BusyBees.Id));
        ClassroomEntry CheckOut(Contact contact) =>
            new(Guid.NewGuid(), AttendanceKind.ChildCheckedOut, DateTimeOffset.UtcNow, ChildId: place.Maya.Id, PickedUpBy: contact.Id);

        Assert.Equal(ClassroomSaveResult.Refuse("Daniel Santos may not pick up Maya Santos."), await store.SaveAsync(CheckOut(family.Daniel)));
        Assert.Equal(ClassroomSaveResult.Refuse("Ben Okafor isn't on Maya Santos's pickup list."), await store.SaveAsync(CheckOut(family.Ben)));
        Assert.Equal(ClassroomSaveResult.Refuse("That person isn't on this child's pickup list."), await store.SaveAsync(CheckOut(family.LeosDad)));
        Assert.Equal(
            ClassroomSaveResult.Refuse("Only a check-out names who picked the child up."),
            await store.SaveAsync(new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildAbsent, DateTimeOffset.UtcNow, ChildId: place.Leo.Id, PickedUpBy: family.LeosDad.Id)));
        Assert.Equal(1, new ClassroomState(await store.LoadDayAsync()).ChildrenPresentIn(place.BusyBees.Id));

        var release = CheckOut(family.Ana);
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveAsync(release));
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveAsync(release));
        // The same id with another person is another event, refused.
        Assert.Equal(ClassroomSaveResult.Refuse("Another event was already stored with this id."), await store.SaveAsync(release with { PickedUpBy = family.Ben.Id }));
        Assert.Equal(0, new ClassroomState(await store.LoadDayAsync()).ChildrenPresentIn(place.BusyBees.Id));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal(family.Ana.Id, (await db.AttendanceEvents.SingleAsync(e => e.Id == release.Id)).PickedUpByContactId);
    }

    [Fact]
    public async Task SomeoneWhoPickedAChildUp_CanBeTakenOffTheChild_AndTheCheckOutStillSaysWho()
    {
        var place = await SavedPlaceAsync("Classroom former pickup");
        var family = await AddFamilyAsync(place);
        var (_, _, grace) = await UnlockedAsync(place);
        var store = await StoreForAsync(grace);
        await store.SaveAsync(new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, RecentTimes.MinutesAgo(1), ChildId: place.Maya.Id, RoomId: place.BusyBees.Id));
        var release = new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedOut, DateTimeOffset.UtcNow, ChildId: place.Maya.Id, PickedUpBy: family.Ana.Id);
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveAsync(release));

        var director = SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id, "Test director");
        var children = new ChildrenService(
            new SignedInDatabase(fixture, director), new CurrentUser { User = director }, TimeProvider.System, Photos, new FileSystemPhotoStore(Path.GetTempPath()));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var links = await db.ChildContacts.AsNoTracking().Where(l => l.ChildId == place.Maya.Id).ToDictionaryAsync(l => l.ContactId, l => l.Id);
        await children.RemoveContactAsync(links[family.Ana.Id]);
        await children.RemoveContactAsync(links[family.Ben.Id]);

        // Neither is on Maya's list now. Ben never picked anyone up, so nothing of him is kept.
        Assert.Equal([family.Daniel.Id], await db.ChildContacts.Where(l => l.ChildId == place.Maya.Id).Select(l => l.ContactId).ToListAsync());
        Assert.Equal("Ana Santos", (await db.Contacts.AsNoTracking().SingleAsync(c => c.Id == family.Ana.Id)).FullName);
        Assert.False(await db.Contacts.AnyAsync(c => c.Id == family.Ben.Id));
        Assert.Equal(family.Ana.Id, (await db.AttendanceEvents.SingleAsync(e => e.Id == release.Id)).PickedUpByContactId);
    }

    [Fact]
    public async Task WhatAParentAllowed_ReachesTheTablet_AndSoDoesItsEnd()
    {
        // Alberta plan, task 18: Maya goes to school from here. The office records it while the tablet is open.
        var place = await SavedPlaceAsync("Classroom leaving");
        var (_, _, grace) = await UnlockedAsync(place);
        var changes = new ClassroomChanges();
        var store = await StoreForAsync(grace, changes);
        using var told = new SemaphoreSlim(0);
        using var watching = store.WatchChanges(() =>
        {
            told.Release();
            return Task.CompletedTask;
        });
        var person = SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id, "Dana Director");
        var director = new LeavingPermissionService(new SignedInDatabase(fixture, person), new CurrentUser { User = person }, TimeProvider.System, changes);
        async Task<ClassroomChild> MayaAsync() => (await store.LoadDayAsync()).Children.Single(c => c.Id == place.Maya.Id);
        Assert.Empty((await MayaAsync()).Leaving!);

        Assert.Empty(await director.AllowAsync(place.Maya.Id, LeavingFor.School, new TimeOnly(8, 20), "On the yellow bus", "Ana Santos, by email"));
        Assert.True(await told.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Empty(await director.AllowAsync(place.Maya.Id, LeavingFor.Home, new TimeOnly(7, 0), null, "Ana Santos, by email"));
        Assert.True(await told.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(
            [new MayLeave(LeavingFor.School, new TimeOnly(8, 20), "On the yellow bus", "Ana Santos, by email"), new MayLeave(LeavingFor.Home, new TimeOnly(7, 0), null, "Ana Santos, by email")],
            (await MayaAsync()).Leaving);
        Assert.Empty((await store.LoadDayAsync()).Children.Single(c => c.Id == place.Leo.Id).Leaving!);

        await store.SaveAsync(new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, RecentTimes.MinutesAgo(2), ChildId: place.Maya.Id, RoomId: place.BusyBees.Id));
        var left = new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedOut, RecentTimes.MinutesAgo(1), ChildId: place.Maya.Id, LeftFor: LeavingFor.School);
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveAsync(left));
        Assert.Equal(LeavingFor.School, new ClassroomState(await store.LoadDayAsync()).Day.Events.Single(e => e.Id == left.Id).LeftFor);

        Assert.Empty(await director.EndAsync(place.Maya.Id, LeavingFor.Home, "Ana Santos, at the door"));
        Assert.Equal([LeavingFor.School], (await MayaAsync()).Leaving!.Select(l => l.LeavesFor));
    }

    [Fact]
    public async Task OnlyACheckOut_CanNameWhoPickedUp_InTheDatabaseToo()
    {
        var place = await SavedPlaceAsync("Classroom pickup constraint");
        var family = await AddFamilyAsync(place);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AttendanceEvents.Add(new AttendanceEvent
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, Kind = AttendanceKind.ChildCheckedIn,
            ChildId = place.Maya.Id, RoomId = place.BusyBees.Id, PickedUpByContactId = family.Ana.Id,
            OccurredAtUtc = DateTimeOffset.UtcNow, ReceivedAtUtc = DateTimeOffset.UtcNow,
        });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_AttendanceEvents_PickedUpBy", error.InnerException!.Message);
    }

    /// <summary>A director registers a tablet at the main centre and sets Grace's PIN; Grace unlocks it.</summary>
    private async Task<(TabletService Director, Guid TabletId, ClaimsPrincipal Grace)> UnlockedAsync(Place place)
    {
        var director = await TabletsForAsync(SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Test director"));
        var credential = await director.RegisterAsync(place.Centre.Id, "Busy Bees tablet");
        await director.SetPinAsync(place.Grace.Id, Pin);
        var tablet = (await director.IdentifyAsync(credential))!;
        var unlocked = await director.UnlockAsync(tablet, place.Grace.Id, Pin);
        Assert.True(unlocked.Succeeded);
        return (director, tablet.TabletId, unlocked.Principal!);
    }

    [Fact]
    public async Task TheDay_HoldsOnlyTheTabletsCentre_WithBadgesStaffKindsAndRules()
    {
        var place = await SavedPlaceAsync("Classroom day");
        var (_, _, grace) = await UnlockedAsync(place);
        var store = await StoreForAsync(grace);

        var day = await store.LoadDayAsync();

        Assert.Equal((place.Centre.Id, "Classroom day main", "America/Toronto", place.Grace.Id), (day.CentreId, day.CentreName, day.TimeZoneId, day.UnlockedBy));
        Assert.Equal(new ProgramDay(new TimeOnly(7, 0), new TimeOnly(18, 0)), day.Program);
        Assert.Equal(
            [new ClassroomRoom(place.BusyBees.Id, "Busy Bees", AgeGroup.Toddler, 15, new RestPeriod(new TimeOnly(12, 30), 90)),
             new ClassroomRoom(place.TinySteps.Id, "Tiny Steps", AgeGroup.Infant, 10)],
            day.Rooms);
        Assert.Equal(["Leo Okafor", "Maya Santos"], day.Children.Select(c => c.Name));
        var maya = day.Children.Single(c => c.Id == place.Maya.Id);
        Assert.Equal((place.BusyBees.Id, new DateOnly(2025, 3, 14)), (maya.RoomId, maya.DateOfBirth));
        Assert.Equal([new HealthBadge("Peanuts", true, "Allergy")], maya.Badges);
        // The cook doesn't sign in to a room, and Jordan has left.
        Assert.Equal(
            [new ClassroomStaff(place.Grace.Id, "Grace Mensah", AdultKind.Employee, true),
             new ClassroomStaff(place.Sam.Id, "Sam Rivera", AdultKind.Supervisor, false)],
            day.Staff);
        Assert.Equal((1, 5), (day.Rules.For(AgeGroup.Toddler).Staff, day.Rules.For(AgeGroup.Toddler).Children));
        Assert.Empty(day.Events);
    }

    [Fact]
    public async Task AnEntry_IsSavedOnce_UnderTheTabletAndStaffMember_AndComesBackInTheDay()
    {
        var place = await SavedPlaceAsync("Classroom save");
        var (_, tabletId, grace) = await UnlockedAsync(place);
        var store = await StoreForAsync(grace);
        var entry = new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, DateTimeOffset.UtcNow.AddSeconds(-30), ChildId: place.Maya.Id, RoomId: place.BusyBees.Id);

        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveAsync(entry));
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveAsync(entry));

        var day = await store.LoadDayAsync();
        var record = Assert.Single(day.Events);
        Assert.Equal((entry.Id, AttendanceKind.ChildCheckedIn, place.Maya.Id, place.BusyBees.Id), (record.Id, record.Kind, record.ChildId, record.RoomId));
        Assert.Equal(1, new ClassroomState(day).ChildrenPresentIn(place.BusyBees.Id));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var stored = await db.AttendanceEvents.SingleAsync(e => e.Id == entry.Id);
        Assert.Equal((tabletId, place.Grace.Id, (Guid?)null), (stored.TabletId, stored.RecordedByStaffMemberId, stored.RecordedByUserId));
        var audit = await db.AuditLog.SingleAsync(a => a.EntityType == "AttendanceEvent" && a.EntityId == entry.Id.ToString());
        Assert.Equal("Grace Mensah on tablet Busy Bees tablet", audit.ActorName);
    }

    [Fact]
    public async Task ASavedEntry_TellsTheCentresOtherScreens_OnlyWhenItIsNew()
    {
        // Milestone 1.2, task 6: two room screens at one centre, each with its own store, as two tablets have.
        var place = await SavedPlaceAsync("Classroom live");
        var (_, _, grace) = await UnlockedAsync(place);
        var changes = new ClassroomChanges();
        var first = await StoreForAsync(grace, changes);
        var second = await StoreForAsync(grace, changes);
        var told = 0;
        var heard = new TaskCompletionSource();
        using var watching = second.WatchChanges(() =>
        {
            Interlocked.Increment(ref told);
            heard.TrySetResult();
            return Task.CompletedTask;
        });
        var entry = new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, DateTimeOffset.UtcNow, ChildId: place.Maya.Id, RoomId: place.BusyBees.Id);

        Assert.Equal(ClassroomSaveResult.Ok, await first.SaveAsync(entry));
        await heard.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, new ClassroomState(await second.LoadDayAsync()).ChildrenPresentIn(place.BusyBees.Id));

        // Sending it again, or an entry refused, changes nothing, so nobody is told.
        await first.SaveAsync(entry);
        await first.SaveAsync(entry with { Id = Guid.NewGuid(), ChildId = place.OtherCentreChild.Id });
        await Task.Delay(500);
        Assert.Equal(1, told);
        Assert.Equal(1, changes.WatcherCount(place.Centre.Id));

        // An office sign-in has no centre to watch.
        var office = await StoreForAsync(SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id), changes);
        office.WatchChanges(() => Task.CompletedTask).Dispose();
        Assert.Equal(1, changes.WatcherCount(place.Centre.Id));
    }

    [Fact]
    public async Task ReportEntries_AreSavedOnce_UnderTheTabletAndStaffMember_AndComeBackInTheDay()
    {
        // Milestone 1.3, task 2: a nap logged on the tablet, then the child's wake time changed.
        var place = await SavedPlaceAsync("Classroom report");
        var (_, tabletId, grace) = await UnlockedAsync(place);
        var store = await StoreForAsync(grace);
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveAsync(
            new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, now.AddSeconds(-60), ChildId: place.Maya.Id, RoomId: place.BusyBees.Id)));

        var nap = new ReportEntryRecord(Guid.NewGuid(), place.Maya.Id, ReportEntryKind.Nap, now.AddSeconds(-40), now.AddSeconds(-40), StartedAtUtc: now.AddSeconds(-50));
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveReportAsync(nap));
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveReportAsync(nap));
        var woke = nap with { Id = Guid.NewGuid(), OccurredAtUtc = now.AddSeconds(-5), ReplacesEntryId = nap.Id, EndedAtUtc = now.AddSeconds(-10) };
        Assert.Equal(ClassroomSaveResult.Ok, await store.SaveReportAsync(woke));
        // Leo isn't checked in, so their report isn't open.
        Assert.Equal(
            ClassroomSaveResult.Refuse("Leo isn't checked in today, so their report isn't open yet."),
            await store.SaveReportAsync(nap with { Id = Guid.NewGuid(), ChildId = place.Leo.Id }));

        var day = await store.LoadDayAsync();
        Assert.Equal([nap.Id, woke.Id], day.ReportEntries.Select(e => e.Id));
        Assert.All(day.ReportEntries, e => Assert.Equal("Grace Mensah", e.RecordedBy));
        var report = new ClassroomState(day).ReportFor(place.Maya.Id);
        var standing = Assert.Single(report);
        Assert.Equal((woke.Id, nap.OccurredAtUtc.UtcTicks / TimeSpan.TicksPerMillisecond, woke.EndedAtUtc!.Value.UtcTicks / TimeSpan.TicksPerMillisecond),
            (standing.Id, standing.OccurredAtUtc.UtcTicks / TimeSpan.TicksPerMillisecond, standing.EndedAtUtc!.Value.UtcTicks / TimeSpan.TicksPerMillisecond));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var stored = await db.ReportEntries.SingleAsync(e => e.Id == woke.Id);
        Assert.Equal((tabletId, place.Grace.Id, (Guid?)null), (stored.TabletId, stored.RecordedByStaffMemberId, stored.RecordedByUserId));
        var audit = await db.AuditLog.SingleAsync(a => a.EntityType == "ReportEntry" && a.EntityId == woke.Id.ToString());
        Assert.Equal("Grace Mensah on tablet Busy Bees tablet", audit.ActorName);
    }

    [Fact]
    public async Task ReportEntriesAboutAnotherCentreOrOrganisation_AreRefused_AndTheirReportsStayOut()
    {
        var place = await SavedPlaceAsync("Classroom report refused");
        var (_, _, grace) = await UnlockedAsync(place);
        var store = await StoreForAsync(grace);
        ReportEntryRecord NoteFor(Child child) =>
            new(Guid.NewGuid(), child.Id, ReportEntryKind.Note, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, Text: "Hello");

        Assert.Equal(ClassroomSaveResult.Refuse("That child isn't at this centre."), await store.SaveReportAsync(NoteFor(place.OtherCentreChild)));
        Assert.Equal(ClassroomSaveResult.Refuse("That child isn't at this centre."), await store.SaveReportAsync(NoteFor(place.OtherOrganisationChild)));

        // The other centre's entries, stored there, don't come into this tablet's day.
        var westDirector = SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.OtherCentreChild.CentreId, "West director");
        var westDatabase = new SignedInDatabase(fixture, westDirector);
        var westUser = new CurrentUser { User = westDirector };
        var west = new AttendanceService(westDatabase, westUser, TimeProvider.System);
        Assert.Equal(AttendanceOutcome.Stored, (await west.RecordAsync(new AttendanceInput(
            Guid.NewGuid(), place.OtherCentreChild.CentreId, AttendanceKind.ChildCheckedIn, DateTimeOffset.UtcNow.AddSeconds(-5),
            place.OtherCentreChild.Id, null, place.OtherCentreChild.RoomId, null))).Outcome);
        var westNote = NoteFor(place.OtherCentreChild);
        Assert.Equal(AttendanceOutcome.Stored, (await new ReportService(westDatabase, westUser, TimeProvider.System).RecordAsync(new ReportEntryInput(
            westNote.Id, place.OtherCentreChild.CentreId, westNote.ChildId, westNote.Kind, westNote.OccurredAtUtc, Text: westNote.Text))).Outcome);
        Assert.Empty((await store.LoadDayAsync()).ReportEntries);
    }

    [Fact]
    public async Task TheDay_CarriesTodaysMenu_ForMealEntries()
    {
        // Milestone 1.3, task 3: the menu of the centre's today, not tomorrow's, and not another centre's.
        var place = await SavedPlaceAsync("Classroom menu");
        var (_, _, grace) = await UnlockedAsync(place);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            MenuItem Item(Guid centreId, DateOnly date, MealKind meal, string food) => new()
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = centreId, Date = date, Meal = meal,
                Food = food, CreatedAtUtc = DateTimeOffset.UtcNow,
            };
            db.MenuItems.AddRange(
                Item(place.Centre.Id, today, MealKind.Lunch, "Chicken, rice and peas"),
                Item(place.Centre.Id, today, MealKind.MorningSnack, "Banana"),
                Item(place.Centre.Id, today.AddDays(1), MealKind.Lunch, "Pasta"),
                Item(place.OtherCentreChild.CentreId, today, MealKind.Lunch, "West lunch"));
            await db.SaveChangesAsync();
        }

        var day = await (await StoreForAsync(grace)).LoadDayAsync();

        Assert.Equal(
            [new MenuMeal(MealKind.MorningSnack, "Banana"), new MenuMeal(MealKind.Lunch, "Chicken, rice and peas")],
            day.TodaysMenu);
    }

    [Fact]
    public async Task EntriesAboutAnotherCentreOrOrganisation_AreRefused()
    {
        var place = await SavedPlaceAsync("Classroom refused");
        var (_, _, grace) = await UnlockedAsync(place);
        var store = await StoreForAsync(grace);
        ClassroomEntry CheckIn(Child child, Room room) =>
            new(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, DateTimeOffset.UtcNow, ChildId: child.Id, RoomId: room.Id);

        Assert.Equal(ClassroomSaveResult.Refuse("That child isn't at this centre."), await store.SaveAsync(CheckIn(place.OtherCentreChild, place.BusyBees)));
        Assert.Equal(ClassroomSaveResult.Refuse("That child isn't at this centre."), await store.SaveAsync(CheckIn(place.OtherOrganisationChild, place.BusyBees)));
        Assert.Equal(ClassroomSaveResult.Refuse("That room isn't at this centre."), await store.SaveAsync(CheckIn(place.Maya, place.Elsewhere)));
        Assert.Equal(
            ClassroomSaveResult.Refuse("That staff member isn't at this centre."),
            await store.SaveAsync(new ClassroomEntry(Guid.NewGuid(), AttendanceKind.StaffSignedOut, DateTimeOffset.UtcNow, StaffMemberId: Guid.NewGuid())));
        Assert.Empty((await store.LoadDayAsync()).Events);
    }

    [Fact]
    public async Task RevokingTheTabletOrRemovingThePin_StopsTheStoreAtTheNextCall()
    {
        var place = await SavedPlaceAsync("Classroom revoke");
        var (director, tabletId, grace) = await UnlockedAsync(place);
        var store = await StoreForAsync(grace);
        Assert.NotNull(await store.LoadDayAsync());

        await director.SetPinAsync(place.Grace.Id, null);
        await Assert.ThrowsAsync<ClassroomLockedException>(() => store.LoadDayAsync());

        await director.SetPinAsync(place.Grace.Id, Pin);
        Assert.NotNull(await store.LoadDayAsync());
        await director.RevokeAsync(tabletId);
        await Assert.ThrowsAsync<ClassroomLockedException>(() => store.LoadDayAsync());
        var entry = new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, DateTimeOffset.UtcNow, ChildId: place.Maya.Id, RoomId: place.BusyBees.Id);
        await Assert.ThrowsAsync<ClassroomLockedException>(() => store.SaveAsync(entry));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.False(await db.AttendanceEvents.AnyAsync(e => e.Id == entry.Id));
    }

    [Fact]
    public async Task AnOfficeSignIn_IsNotAClassroomTablet()
    {
        var place = await SavedPlaceAsync("Classroom office");
        var store = await StoreForAsync(SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id));

        await Assert.ThrowsAsync<ClassroomLockedException>(() => store.LoadDayAsync());
    }

    [Theory]
    [InlineData(StaffKind.Employee, AdultKind.Employee)]
    [InlineData(StaffKind.Supervisor, AdultKind.Supervisor)]
    [InlineData(StaffKind.StudentEmployee, AdultKind.EmployeeStudent)]
    [InlineData(StaffKind.DutyParent, AdultKind.DutyParent)]
    [InlineData(StaffKind.ResourceConsultant, AdultKind.ResourceConsultant)]
    [InlineData(StaffKind.StudentOrVolunteer, AdultKind.Volunteer)]
    public void StaffKinds_MapToWhoCounts(StaffKind kind, AdultKind adult) =>
        Assert.Equal(adult, ServerClassroomStore.AdultKindOf(kind));
}
