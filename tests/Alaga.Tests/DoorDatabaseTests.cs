using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Gaps in the plan, task 3, against SQL Server: a guardian in front of a centre's tablet checks their own
/// children in and out, which counts at once and says who it was; a code from anywhere else, or an old one,
/// opens nothing; nobody reaches a child who isn't theirs; and only a director turns it on.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class DoorDatabaseTests(AspireAppFixture fixture)
{
    // A Tuesday, in Calgary (UTC-6 all year).
    private static readonly DateOnly Today = new(2027, 1, 12);

    private static DateTimeOffset At(int hour, int minute = 0) => new DateTimeOffset(2027, 1, 12, hour, minute, 0, TimeSpan.FromHours(-6)).ToUniversalTime();

    private const string CodeIsOver = "That code doesn't work any more, or it isn't from your centre. Scan the one that is on the tablet now.";
    private const string NotFound = "There's no child here that you can see.";

    /// <summary>A clock that moves on a little each time it is read, so what is recorded later is later.</summary>
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now = Now.AddMilliseconds(10);
    }

    /// <summary>Two centres of one organisation. Parents check their children in at the first.</summary>
    /// <param name="Maya">Comes on weekdays, like her sister Ines.</param>
    /// <param name="Nico">Their brother, who has no room yet.</param>
    /// <param name="Zoe">Ana's too, at the other centre.</param>
    /// <param name="Leo">Femi's.</param>
    /// <param name="Ana">Their mother, who picks them up. The others are Maya's: a father who isn't on her pickup list, one who may never have her, and a grandmother who isn't a guardian.</param>
    private sealed record Place(
        Guid OrganisationId, Guid Centre, Guid OtherCentre, Guid Room, Guid Maya, Guid Ines, Guid Nico, Guid Zoe, Guid Leo, Guid Grace,
        ClaimsPrincipal Ana, ClaimsPrincipal Omar, ClaimsPrincipal Daniel, ClaimsPrincipal Nana, ClaimsPrincipal Femi, IReadOnlyDictionary<string, Guid> Contacts)
    {
        public Clock Clock { get; } = new(At(7, 50));

        public ClassroomChanges Changes { get; } = new();

        public ClaimsPrincipal Director { get; } = SignedInDatabase.Person(OrganisationId, Role.Director, Centre, "Dana Director");

        public ClaimsPrincipal Owner { get; } = SignedInDatabase.Person(OrganisationId, Role.Owner, null, "Olive Owner");

        public ClaimsPrincipal Educator { get; } = SignedInDatabase.Person(OrganisationId, Role.Educator, Centre, "Ben Carter");
    }

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var (now, id) = (At(6), Guid.NewGuid());
        Centre Centre(string which, bool parentsCheckIn) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, Name = $"{name} {which}", Province = Provinces.Alberta, TimeZoneId = "America/Edmonton",
            OpensAt = new(7, 0), ClosesAt = new(18, 0), CreatedAtUtc = now, ParentsCheckIn = parentsCheckIn,
        };
        Room Room(Centre centre) => new() { Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, Name = "Foxes", AgeGroup = AgeGroup.DayCare19MonthsTo2Years, LicensedCapacity = 12, CreatedAtUtc = now };
        var (centre, other) = (Centre("north", true), Centre("south", false));
        var (foxes, otherFoxes) = (Room(centre), Room(other));
        Child Child(string first, string last, Room? room, Centre? at = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = (at ?? centre).Id, RoomId = room?.Id, FirstName = first, LastName = last,
            DateOfBirth = new(2024, 11, 1), StartDate = new(2026, 9, 1), CreatedAtUtc = now,
        };
        var (maya, ines, nico) = (Child("Maya", "Santos", foxes), Child("Ines", "Santos", foxes), Child("Nico", "Santos", null));
        var (zoe, leo) = (Child("Zoe", "Santos", otherFoxes, other), Child("Leo", "Okafor", foxes));
        var grace = new StaffMember { Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = now };

        var people = new List<object>();
        var contacts = new Dictionary<string, Guid>();
        ClaimsPrincipal Person(string fullName, string relationship, bool guardian, PickupPermission pickup, params Child[] children)
        {
            var user = new AlagaUser { Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@door.test", Email = $"{Guid.NewGuid():N}@door.test", DisplayName = fullName, CreatedAtUtc = now };
            var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = id, FullName = fullName, UserId = user.Id, CreatedAtUtc = now };
            contacts[fullName] = contact.Id;
            people.AddRange([user, contact, .. children.Select(c => new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = id, ChildId = c.Id, ContactId = contact.Id, Relationship = relationship, IsGuardian = guardian, Pickup = pickup, CreatedAtUtc = now,
            })]);
            var person = SignedInDatabase.Person(id, Role.Parent, centreId: null, fullName);
            var identity = (ClaimsIdentity)person.Identity!;
            identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
            return person;
        }
        var place = new Place(id, centre.Id, other.Id, foxes.Id, maya.Id, ines.Id, nico.Id, zoe.Id, leo.Id, grace.Id,
            Ana: Person("Ana Santos", "Mother", guardian: true, PickupPermission.MayPickUp, maya, ines, nico, zoe),
            Omar: Person("Omar Santos", "Father", guardian: true, PickupPermission.NotOnPickupList, maya),
            Daniel: Person("Daniel Lind", "Father", guardian: true, PickupPermission.MayNotPickUp, maya),
            Nana: Person("Nana Santos", "Grandmother", guardian: false, PickupPermission.MayPickUp, maya),
            Femi: Person("Femi Okafor", "Father", guardian: true, PickupPermission.MayPickUp, leo), contacts);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(new Organisation { Id = id, Name = name, CreatedAtUtc = now }, centre, other, foxes, otherFoxes, maya, ines, nico, zoe, leo, grace);
        db.AddRange(people);
        await db.SaveChangesAsync();
        return place;
    }

    private FamilyService Family(Place place, ClaimsPrincipal user)
    {
        var (database, person) = (new SignedInDatabase(fixture, user), new CurrentUser { User = user });
        var links = new PhotoLinks(new EphemeralDataProtectionProvider(), TimeProvider.System);
        return new(database, person, new ChildrenService(database, person, place.Clock, links, new FileSystemPhotoStore(Path.GetTempPath())), links, place.Clock);
    }

    private AttendanceService Attendance(Place place, ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, place.Clock, place.Changes);

    private DoorService Door(Place place, ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), Family(place, user), Attendance(place, user), place.Clock);

    private async Task<TabletService> TabletsAsync(Place place, ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, new PasswordHasher<StaffMember>(), place.Clock);

    /// <summary>A tablet a director puts at a centre's door.</summary>
    private async Task<TabletAuthentication.DeviceCredential> TabletAsync(Place place, Guid? centre = null) =>
        await (await TabletsAsync(place, place.Owner)).RegisterAsync(centre ?? place.Centre, "Front door");

    /// <summary>The code on a tablet now, as a phone's camera reads it.</summary>
    private static string CodeOn(Place place, TabletAuthentication.DeviceCredential tablet) => DoorCodes.At(tablet.SecretHash, place.Clock.Now);

    private static Dictionary<Guid, Guid> Chosen(params Guid[] children) => children.ToDictionary(c => c, _ => Guid.NewGuid());

    private async Task<List<AttendanceEvent>> StoredAsync(Place place)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
        return await db.AttendanceEvents.AsNoTracking().Where(e => e.CentreId == place.Centre || e.CentreId == place.OtherCentre).OrderBy(e => e.OccurredAtUtc).ToListAsync();
    }

    [Fact]
    public async Task AParentAtTheDoor_ChecksTheirChildrenIn_AndLaterOut_AndItSaysWhoItWas()
    {
        var place = await SavedPlaceAsync("Door in and out");
        var tablet = await TabletAsync(place);
        var door = Door(place, place.Ana);
        Assert.True(await door.IsOnForMeAsync());

        // Their own children at this centre, and no others: not Leo, nor Zoe, who goes to the other centre.
        var code = CodeOn(place, tablet);
        var visit = (await door.OpenAsync(code, DoorCodes.OpensFor))!;
        Assert.Equal((tablet.TabletId, place.Centre, "Door in and out north"), (visit.TabletId, visit.CentreId, visit.CentreName));
        Assert.Equal(
            [("Ines Santos", "Ines", "Not here yet", true, null), ("Maya Santos", "Maya", "Not here yet", true, null),
                ("Nico Santos", "Nico", "Not here yet", true, "Nico doesn't have a room yet. Only staff can do the check-in.")],
            visit.Children.Select(c => (c.Name, c.GoesBy, c.Status, c.IsTicked(visit.NowUtc), c.AskStaff)));

        // Both girls, the page sent twice.
        var both = Chosen(place.Maya, place.Ines);
        var heard = new SemaphoreSlim(0);
        using (place.Changes.Watch(place.Centre, () => Task.FromResult(heard.Release())))
        {
            Assert.Null(await door.RecordAsync(code, checkIn: true, both));
            Assert.True(await heard.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        Assert.Null(await door.RecordAsync(code, checkIn: true, both));
        var stored = await StoredAsync(place);
        Assert.Equal(2, stored.Count);
        Assert.Equal(both.Values.Order(), stored.Select(e => e.Id).Order());
        Assert.All(stored, e => Assert.Equal(
            (AttendanceKind.ChildCheckedIn, place.Room, tablet.TabletId, place.Contacts["Ana Santos"], AlagaClaims.UserIdOf(place.Ana), (Guid?)null, (Guid?)null),
            (e.Kind, e.RoomId!.Value, e.TabletId!.Value, e.RecordedByContactId!.Value, e.RecordedByUserId, e.RecordedByStaffMemberId, e.PickedUpByContactId)));
        Assert.All(stored, e => Assert.InRange(e.OccurredAtUtc, At(7, 50), At(7, 51)));

        // The classroom's own list has them at once, with the parent's name.
        var tablets = await TabletsAsync(place, place.Director);
        await tablets.SetPinAsync(place.Grace, "2468");
        var room = (await tablets.UnlockAsync((await tablets.IdentifyAsync(tablet))!, place.Grace, "2468")).Principal!;
        var store = new ServerClassroomStore(new SignedInDatabase(fixture, room), new CurrentUser { User = room }, Attendance(place, room), await TabletsAsync(place, room));
        var day = await store.LoadDayAsync();
        Assert.Equal([place.Ines, place.Maya], day.Events.Where(e => e.ByParent == "Ana Santos" && e.Kind == AttendanceKind.ChildCheckedIn).Select(e => e.ChildId!.Value).OrderBy(c => c != place.Ines));

        // She stays a little; a page she opens now ticks nobody, because they have only just come.
        place.Clock.Now = At(8);
        Assert.DoesNotContain((await door.OpenAsync(CodeOn(place, tablet), DoorCodes.OpensFor))!.Children, c => c.IsHere && c.IsTicked(place.Clock.Now));

        // In the afternoon she takes Maya home, and Ines stays for her swimming lesson.
        place.Clock.Now = At(16, 5);
        code = CodeOn(place, tablet);
        visit = (await door.OpenAsync(code, DoorCodes.OpensFor))!;
        Assert.Equal([true, true], visit.Children.Where(c => c.IsHere).Select(c => c.IsTicked(visit.NowUtc)));
        Assert.Null(await door.RecordAsync(code, checkIn: false, Chosen(place.Maya)));
        var left = (await StoredAsync(place)).Last();
        Assert.Equal((AttendanceKind.ChildCheckedOut, place.Maya, place.Contacts["Ana Santos"], place.Contacts["Ana Santos"], (Guid?)null, (LeavingFor?)null),
            (left.Kind, left.ChildId!.Value, left.PickedUpByContactId!.Value, left.RecordedByContactId!.Value, left.RoomId, left.LeftFor));
        Assert.Equal(["Here since 7:50 AM", "Gone home at 4:05 PM", "Not here yet"], (await door.MyChildrenAsync()).Select(c => c.Status));

        // The office's log says how, and by whom.
        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, place.Owner), new CurrentUser { User = place.Owner }).PageAsync(null);
        var line = lines.First(l => l.Summary == "Attendance: Maya Santos checked out");
        Assert.Equal("Ana Santos", line.Who);
        Assert.Contains("By the parent, on their own phone at the door", line.Details);
        Assert.Contains("Released to: Ana Santos", line.Details);
    }

    [Fact]
    public async Task OnlyACodeThatATabletAtTheirCentreShowsNow_OpensAnything()
    {
        var place = await SavedPlaceAsync("Door codes");
        var elsewhere = await SavedPlaceAsync("Door codes elsewhere");
        var (tablet, south, theirs) = (await TabletAsync(place), await TabletAsync(place, place.OtherCentre), await TabletAsync(elsewhere));
        var ana = Door(place, place.Ana);
        var code = CodeOn(place, tablet);

        async Task Refused(string? code)
        {
            Assert.Null(await ana.OpenAsync(code, DoorCodes.WorksFor));
            Assert.Equal(CodeIsOver, await ana.RecordAsync(code, checkIn: true, Chosen(place.Maya)));
        }
        await Refused(null);
        await Refused("");
        await Refused("not a code");
        await Refused(code[..7]);
        await Refused(code[..7] + (code[7] == '0' ? '1' : '0'));
        // Another organisation's tablet, and one at her own organisation's centre that leaves it to staff, where Zoe goes.
        await Refused(CodeOn(elsewhere, theirs));
        await Refused(CodeOn(place, south));

        // As someone types it from the screen.
        Assert.NotNull(await ana.OpenAsync(DoorCodes.Show(code).ToLowerInvariant(), DoorCodes.OpensFor));

        // Five minutes to open it, and fifteen for the page it opened.
        place.Clock.Now = At(7, 56);
        Assert.Null(await ana.OpenAsync(code, DoorCodes.OpensFor));
        place.Clock.Now = At(8, 4);
        Assert.Null(await ana.RecordAsync(code, checkIn: true, Chosen(place.Maya)));
        place.Clock.Now = At(8, 6);
        await Refused(code);

        // A code of a tablet that a director removed since, though it is fresh.
        code = CodeOn(place, tablet);
        Assert.NotNull(await ana.OpenAsync(code, DoorCodes.OpensFor));
        await (await TabletsAsync(place, place.Director)).RevokeAsync(tablet.TabletId);
        await Refused(code);
        Assert.Single(await StoredAsync(place));

        // And of one that still hangs there, once the centre stops using it.
        var other = await TabletAsync(place);
        code = CodeOn(place, other);
        Assert.NotNull(await ana.OpenAsync(code, DoorCodes.OpensFor));
        await (await TabletsAsync(place, place.Director)).SetParentsCheckInAsync(place.Centre, isOn: false);
        await Refused(code);
        Assert.False(await ana.IsOnForMeAsync());
        Assert.Empty(await ana.MyChildrenAsync());
        Assert.Single(await StoredAsync(place));
    }

    [Fact]
    public async Task NobodyReachesAChildWhoIsntTheirs_NorTakesOneHomeWithoutBeingOnTheirPickupList()
    {
        var place = await SavedPlaceAsync("Door who");
        var tablet = await TabletAsync(place);
        var code = CodeOn(place, tablet);

        // Another family's child, Ana's own at the other centre, or one that doesn't exist: nothing at all is recorded.
        var ana = Door(place, place.Ana);
        Assert.Equal(NotFound, await ana.RecordAsync(code, checkIn: true, Chosen(place.Leo)));
        Assert.Equal(NotFound, await ana.RecordAsync(code, checkIn: true, Chosen(place.Maya, place.Zoe)));
        Assert.Equal(NotFound, await ana.RecordAsync(code, checkIn: true, Chosen(Guid.NewGuid())));
        Assert.Equal("Tick who is coming in.", await ana.RecordAsync(code, checkIn: true, Chosen()));
        Assert.Equal("Tick who is leaving.", await ana.RecordAsync(code, checkIn: false, Chosen()));
        Assert.Equal("Nico doesn't have a room yet. Only staff can do the check-in.", await ana.RecordAsync(code, checkIn: true, Chosen(place.Maya, place.Nico)));
        Assert.Empty(await StoredAsync(place));

        // Who may never have her, who isn't her guardian, and staff, who have the tablet for it.
        foreach (var other in new[] { place.Daniel, place.Nana, place.Educator, place.Director })
        {
            var door = Door(place, other);
            Assert.False(await door.IsOnForMeAsync());
            Assert.Empty(await door.MyChildrenAsync());
            Assert.Null(await door.OpenAsync(code, DoorCodes.OpensFor));
            Assert.Equal(CodeIsOver, await door.RecordAsync(code, checkIn: true, Chosen(place.Maya)));
        }

        // Her father may bring her, and isn't on the list of who takes her home.
        var omar = Door(place, place.Omar);
        Assert.Null(await omar.RecordAsync(code, checkIn: true, Chosen(place.Maya)));
        var maya = Assert.Single((await omar.OpenAsync(code, DoorCodes.OpensFor))!.Children);
        Assert.Equal((true, "You aren't on Maya's pickup list. Only staff can do the check-out."), (maya.IsHere, maya.AskStaff));
        Assert.Equal(maya.AskStaff, await omar.RecordAsync(code, checkIn: false, Chosen(place.Maya)));
        // Leo's father sees Leo, and not her.
        Assert.Equal([place.Leo], (await Door(place, place.Femi).OpenAsync(code, DoorCodes.OpensFor))!.Children.Select(c => c.Id));
        Assert.Equal(AttendanceKind.ChildCheckedIn, Assert.Single(await StoredAsync(place)).Kind);
    }

    [Fact]
    public async Task AChildWhoIsInOrOutAlready_StaysAsTheyAre()
    {
        var place = await SavedPlaceAsync("Door already");
        var tablet = await TabletAsync(place);
        var (ana, omar, staff) = (Door(place, place.Ana), Door(place, place.Omar), Attendance(place, place.Educator));

        // Grace was quicker with Maya, while Ana's page was open.
        var code = CodeOn(place, tablet);
        Assert.Equal(AttendanceOutcome.Stored, (await staff.RecordAsync(new(Guid.NewGuid(), place.Centre, AttendanceKind.ChildCheckedIn, place.Clock.Now, ChildId: place.Maya, RoomId: place.Room))).Outcome);
        Assert.Null(await ana.RecordAsync(code, checkIn: true, Chosen(place.Maya, place.Ines)));
        Assert.Equal([(place.Maya, null), (place.Ines, (Guid?)place.Contacts["Ana Santos"])], (await StoredAsync(place)).Select(e => (e.ChildId!.Value, e.RecordedByContactId)));
        // Her father, a minute later.
        Assert.Null(await omar.RecordAsync(code, checkIn: true, Chosen(place.Maya)));
        // Somebody who isn't here can't leave.
        Assert.Null(await ana.RecordAsync(code, checkIn: false, Chosen(place.Nico)));
        Assert.Equal(2, (await StoredAsync(place)).Count);
    }

    [Fact]
    public async Task AChildTheFamilySaidIsAway_IsntTicked_AndCanComeAllTheSame()
    {
        var place = await SavedPlaceAsync("Door away");
        var tablet = await TabletAsync(place);
        var ana = Door(place, place.Ana);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId)))
        {
            db.AttendanceNotices.Add(new AttendanceNotice
            {
                Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, ChildId = place.Maya, Kind = AttendanceNoticeKind.Away, FirstDay = Today, LastDay = Today,
                Reason = AwayReason.Sick, ToldBy = "Ana Santos", Heard = HeardBy.Phone, RecordedAtUtc = At(7), RecordedByName = "Dana Director",
            });
            // And Ines comes on Mondays only.
            var week = new ChildSchedule { Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, ChildId = place.Ines, StartsOn = new(2026, 9, 1), RecordedAtUtc = At(6), RecordedByName = "Dana Director" };
            week.Set(DayOfWeek.Monday, (new(8, 0), new(16, 30)));
            db.Add(week);
            await db.SaveChangesAsync();
        }

        var code = CodeOn(place, tablet);
        var visit = (await ana.OpenAsync(code, DoorCodes.OpensFor))!;
        Assert.Equal([("Ines", "Not here yet", false), ("Maya", "Away today", false), ("Nico", "Not here yet", true)], visit.Children.Select(c => (c.GoesBy, c.Status, c.IsTicked(visit.NowUtc))));

        Assert.Null(await ana.RecordAsync(code, checkIn: true, Chosen(place.Maya, place.Ines)));
        Assert.Equal(["Here since 7:50 AM", "Here since 7:50 AM", "Not here yet"], (await ana.MyChildrenAsync()).Select(c => c.Status));
    }

    [Fact]
    public async Task OnlyADirector_TurnsItOn_AndTheLogSaysSo()
    {
        var place = await SavedPlaceAsync("Door switch");
        var south = await TabletAsync(place, place.OtherCentre);
        Assert.Equal([("Door switch north", true), ("Door switch south", false)], (await (await TabletsAsync(place, place.Owner)).LoadAsync()).Select(c => (c.CentreName, c.ParentsCheckIn)));

        // An educator, a parent, and the director of the other centre.
        foreach (var other in new[] { place.Educator, place.Ana, place.Director })
        {
            var refused = await TabletsAsync(place, other);
            await Assert.ThrowsAsync<TabletRefusedException>(() => refused.SetParentsCheckInAsync(place.OtherCentre, isOn: true));
        }
        var elsewhere = await SavedPlaceAsync("Door switch elsewhere");
        var stranger = await TabletsAsync(elsewhere, elsewhere.Owner);
        await Assert.ThrowsAsync<TabletRefusedException>(() => stranger.SetParentsCheckInAsync(place.OtherCentre, isOn: true));

        var owner = await TabletsAsync(place, place.Owner);
        var tablet = (await owner.IdentifyAsync(south))!;
        Assert.Equal((false, null), (tablet.ParentsCheckIn, DoorDrawing.For(tablet, place.Clock.Now, new Uri("https://alaga.example/"))));
        await owner.SetParentsCheckInAsync(place.OtherCentre, isOn: true);
        tablet = (await owner.IdentifyAsync(south))!;
        Assert.True(tablet.ParentsCheckIn);
        // What the tablet draws is what opens the page.
        var shown = DoorDrawing.For(tablet, place.Clock.Now, new Uri("https://alaga.example/"))!;
        Assert.Equal([place.Zoe], (await Door(place, place.Ana).OpenAsync(shown.Code, DoorCodes.OpensFor))!.Children.Select(c => c.Id));

        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, place.Owner), new CurrentUser { User = place.Owner }).PageAsync(null);
        var line = Assert.Single(lines, l => l.Details.Contains("Parents check children in and out: no → yes"));
        Assert.Equal("Olive Owner", line.Who);
    }

    [Fact]
    public async Task ACheckInByAParent_IsStoredOnlyAsOne()
    {
        var place = await SavedPlaceAsync("Door shape");
        var tablet = await TabletAsync(place);
        var (ana, omar) = (place.Contacts["Ana Santos"], place.Contacts["Omar Santos"]);
        AttendanceEvent Event(AttendanceKind kind) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.OrganisationId, CentreId = place.Centre, Kind = kind, ChildId = place.Maya, OccurredAtUtc = At(8), ReceivedAtUtc = At(8),
            TabletId = tablet.TabletId, RoomId = kind is AttendanceKind.ChildCheckedIn or AttendanceKind.ChildMoved ? place.Room : null, RecordedByContactId = ana,
            PickedUpByContactId = kind == AttendanceKind.ChildCheckedOut ? ana : null,
        };
        async Task<string?> RefusedByAsync(Action<AttendanceEvent> change, AttendanceKind kind)
        {
            await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.OrganisationId));
            var stored = Event(kind);
            change(stored);
            db.AttendanceEvents.Add(stored);
            try
            {
                await db.SaveChangesAsync();
                return null;
            }
            catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 547 } why)
            {
                return why.Message;
            }
        }
        const string shape = "CK_AttendanceEvents_RecordedByContact";

        Assert.Null(await RefusedByAsync(_ => { }, AttendanceKind.ChildCheckedIn));
        Assert.Null(await RefusedByAsync(_ => { }, AttendanceKind.ChildCheckedOut));
        // Not by staff and a parent at once; not an absence or a move; and not with somebody else, or nobody.
        Assert.Contains(shape, await RefusedByAsync(e => e.RecordedByStaffMemberId = place.Grace, AttendanceKind.ChildCheckedIn), StringComparison.Ordinal);
        Assert.Contains(shape, await RefusedByAsync(_ => { }, AttendanceKind.ChildAbsent), StringComparison.Ordinal);
        Assert.Contains(shape, await RefusedByAsync(_ => { }, AttendanceKind.ChildMoved), StringComparison.Ordinal);
        Assert.Contains(shape, await RefusedByAsync(e => e.PickedUpByContactId = omar, AttendanceKind.ChildCheckedOut), StringComparison.Ordinal);
        Assert.Contains(shape, await RefusedByAsync(e => e.PickedUpByContactId = null, AttendanceKind.ChildCheckedOut), StringComparison.Ordinal);
        Assert.Contains(shape, await RefusedByAsync(e => (e.PickedUpByContactId, e.LeftFor) = (null, LeavingFor.Home), AttendanceKind.ChildCheckedOut), StringComparison.Ordinal);
        // Nor by a contact of another organisation.
        var elsewhere = await SavedPlaceAsync("Door shape elsewhere");
        Assert.Contains("FK_AttendanceEvents_Contacts", await RefusedByAsync(e => e.RecordedByContactId = elsewhere.Contacts["Ana Santos"], AttendanceKind.ChildCheckedIn), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AParentWhoCheckedAChildIn_CanStillBeTakenOffTheChild_AndTheRecordKeepsTheirName()
    {
        var place = await SavedPlaceAsync("Door removed");
        var tablet = await TabletAsync(place);
        Assert.Null(await Door(place, place.Omar).RecordAsync(CodeOn(place, tablet), checkIn: true, Chosen(place.Maya)));
        Guid link;
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            // His account is closed, so nothing else keeps his contact.
            var omar = await db.Contacts.SingleAsync(c => c.Id == place.Contacts["Omar Santos"]);
            omar.UserId = null;
            link = (await db.ChildContacts.SingleAsync(c => c.ContactId == omar.Id)).Id;
            await db.SaveChangesAsync();
        }

        var children = new ChildrenService(
            new SignedInDatabase(fixture, place.Director), new CurrentUser { User = place.Director }, place.Clock,
            new PhotoLinks(new EphemeralDataProtectionProvider(), TimeProvider.System), new FileSystemPhotoStore(Path.GetTempPath()));
        await children.RemoveContactAsync(link);

        var day = await Attendance(place, place.Director).DayAsync(place.Centre, Today);
        Assert.Equal("Omar Santos", Assert.Single(day.Events).ByParent);
    }
}
