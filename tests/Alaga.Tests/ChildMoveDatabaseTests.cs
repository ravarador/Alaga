using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Classroom;
using Alaga.Web.Children;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Inspection;
using Alaga.Web.Observations;
using Alaga.Web.Photos;
using Alaga.Web.Reports;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.3, task 3, against SQL Server: an owner moves Maya from North to East on a chosen
/// day. Until that day she stays at North; on it the mover changes her centre and room. Her
/// family still sees North's report and observation, East's tablet has her medication, and North
/// keeps its daily report and attendance, which still name her on its inspection dashboard. Only
/// someone who manages both centres can move a child; a move is only made or cancelled once, and
/// another organisation sees none of it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ChildMoveDatabaseTests(AspireAppFixture fixture)
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);
    private static readonly IPasswordHasher<StaffMember> Hasher = new PasswordHasher<StaffMember>();

    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed record Place(Organisation Organisation, Centre North, Centre East, Room Owls, Room Cubs, Child Maya, AlagaUser Ana, StaffMember Grace);

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Toronto).DateTime);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        Centre Centre(string centreName) => new() { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = centreName, TimeZoneId = "America/Toronto", CreatedAtUtc = now };
        var (north, east) = (Centre("North"), Centre("East"));
        Room Room(Centre centre, string roomName) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = roomName,
            AgeGroup = AgeGroup.Preschool, LicensedCapacity = 16, CreatedAtUtc = now,
        };
        var (owls, cubs) = (Room(north, "Owls"), Room(east, "Cubs"));
        var maya = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = north.Id, RoomId = owls.Id,
            FirstName = "Maya", LastName = "Santos", DateOfBirth = new DateOnly(2023, 3, 1), CreatedAtUtc = now,
        };
        var email = $"{Guid.NewGuid():N}@moves.test";
        var ana = new AlagaUser { Id = Guid.NewGuid(), UserName = email, Email = email, DisplayName = "Ana Santos", CreatedAtUtc = now };
        var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Ana Santos", UserId = ana.Id, CreatedAtUtc = now };
        var grace = new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = east.Id, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = now,
        };

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Users.Add(ana);
        db.AddRange(organisation, north, east, owls, cubs, maya, contact, grace);
        db.Add(new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = maya.Id, ContactId = contact.Id,
            Relationship = "Mother", IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now,
        });
        await db.SaveChangesAsync();
        return new Place(organisation, north, east, owls, cubs, maya, ana, grace);
    }

    private static ClaimsPrincipal Owner(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Owner, centreId: null, "Olivia Owner");

    private static ClaimsPrincipal Parent(Place place)
    {
        var person = SignedInDatabase.Person(place.Organisation.Id, Role.Parent, centreId: null, "Ana Santos");
        var identity = (ClaimsIdentity)person.Identity!;
        identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, place.Ana.Id.ToString()));
        return person;
    }

    private ChildMoveService Moves(ClaimsPrincipal user, TimeProvider? time = null) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, time ?? TimeProvider.System);

    private FamilyService Family(ClaimsPrincipal user)
    {
        var database = new SignedInDatabase(fixture, user);
        var currentUser = new CurrentUser { User = user };
        var children = new ChildrenService(database, currentUser, TimeProvider.System, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        return new FamilyService(database, currentUser, children, Links, TimeProvider.System);
    }

    /// <summary>Midnight starting a local day in Toronto, plus a minute.</summary>
    private static DateTimeOffset JustAfterMidnight(DateOnly day) =>
        new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(0, 1)), Toronto), TimeSpan.Zero);

    /// <summary>
    /// Yesterday at North: Maya checked in and never checked out, a note in her daily report, the
    /// report sent, and an observation shared with the family. A medication her mother authorized
    /// from today, and a message from her mother to the centre.
    /// </summary>
    private async Task<DateOnly> NorthRecordsAsync(Place place)
    {
        var yesterday = Today.AddDays(-1);
        var at = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(yesterday.ToDateTime(new TimeOnly(9, 0)), Toronto), TimeSpan.Zero);
        var (orgId, northId, mayaId) = (place.Organisation.Id, place.North.Id, place.Maya.Id);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(orgId));
        db.AttendanceEvents.Add(new AttendanceEvent
        {
            Id = Guid.NewGuid(), OrganisationId = orgId, CentreId = northId, Kind = AttendanceKind.ChildCheckedIn,
            ChildId = mayaId, RoomId = place.Owls.Id, OccurredAtUtc = at, ReceivedAtUtc = at,
        });
        db.ReportEntries.Add(new ReportEntry
        {
            Id = Guid.NewGuid(), OrganisationId = orgId, CentreId = northId, ChildId = mayaId, Kind = ReportEntryKind.Note,
            Text = "Painted a rainbow at North.", OccurredAtUtc = at.AddHours(1), ReceivedAtUtc = at.AddHours(1),
        });
        db.ReportSends.Add(new ReportSend
        {
            Id = Guid.NewGuid(), OrganisationId = orgId, CentreId = northId, ChildId = mayaId, Date = yesterday,
            SentAtUtc = at.AddHours(8), EntryCount = 1, EmailCount = 1,
        });
        var observation = new Observation
        {
            Id = Guid.NewGuid(), OrganisationId = orgId, CentreId = northId, ObservedOn = yesterday, Text = "Counted the blocks to ten.",
            Foundations = LearningFoundation.Engagement, SharedWithFamily = true, RecordedAtUtc = at, RecordedByName = "Grace Mensah",
        };
        observation.Children.Add(new ObservationChild { Id = Guid.NewGuid(), OrganisationId = orgId, ObservationId = observation.Id, ChildId = mayaId });
        db.Observations.Add(observation);
        db.MedicationAuthorizations.Add(new MedicationAuthorization
        {
            Id = Guid.NewGuid(), OrganisationId = orgId, CentreId = northId, ChildId = mayaId,
            Medication = "Salbutamol inhaler", Amount = "2 puffs", Times = "12:00", StartsOn = Today, EndsOn = Today.AddDays(7),
            AuthorizedAtUtc = at, AuthorizedByName = "Ana Santos",
        });
        var thread = new MessageThread { Id = Guid.NewGuid(), OrganisationId = orgId, CentreId = northId, ChildId = mayaId, CreatedAtUtc = at };
        thread.Messages.Add(new Message
        {
            Id = Guid.NewGuid(), OrganisationId = orgId, ThreadId = thread.Id, FromFamily = true, Text = "Maya starts at East soon!",
            SentAtUtc = at, SenderName = "Ana Santos", SenderUserId = place.Ana.Id,
        });
        db.MessageThreads.Add(thread);
        await db.SaveChangesAsync();
        return yesterday;
    }

    [Fact]
    public async Task APlannedMove_HappensOnItsDay_AndEachCentreKeepsWhatIsItsOwn()
    {
        var place = await SavedPlaceAsync("Moves");
        var yesterday = await NorthRecordsAsync(place);
        var owner = Owner(place);
        var time = new SettableTime(DateTimeOffset.UtcNow);
        var tomorrow = Today.AddDays(1);

        var before = (await Moves(owner, time).ForAsync(place.Maya.Id))!;
        Assert.True(before.CanMove);
        Assert.Equal("East", Assert.Single(before.Destinations).Name);
        Assert.Equal(["Cubs"], before.Destinations[0].Rooms.Select(r => r.Name));
        Assert.Null(before.Pending);

        Assert.Empty(await Moves(owner, time).RecordAsync(place.Maya.Id, place.East.Id, place.Cubs.Id, tomorrow));
        var planned = (await Moves(owner, time).ForAsync(place.Maya.Id))!;
        Assert.Equal($"Moving from North to East (Cubs) on {ChildMoveRules.Day(tomorrow)}", planned.Pending!.Text);
        Assert.Equal("Olivia Owner", planned.Pending.RecordedByName);

        // Before the day nothing moves; just after midnight at East, Maya moves.
        // (The mover makes every organisation's due moves; other tests' may be among them.)
        await ChildMoving.MoveDueAsync(await fixture.DatabaseOptionsAsync(), time, NullLogger.Instance);
        Assert.Equal(place.North.Id, (await ChildAsync(place)).CentreId);
        time.Now = JustAfterMidnight(tomorrow);
        Assert.True(await ChildMoving.MoveDueAsync(await fixture.DatabaseOptionsAsync(), time, NullLogger.Instance) >= 1);
        Assert.Equal(0, await ChildMoving.MoveDueAsync(await fixture.DatabaseOptionsAsync(), time, NullLogger.Instance));
        var moved = await ChildAsync(place);
        Assert.Equal((place.East.Id, (Guid?)place.Cubs.Id), (moved.CentreId, moved.RoomId));
        var after = (await Moves(owner, time).ForAsync(place.Maya.Id))!;
        Assert.Null(after.Pending);
        Assert.Equal([$"Moved from North to East (Cubs) on {ChildMoveRules.Day(tomorrow)}"], after.History.Select(r => r.Text));

        // North keeps yesterday's report and attendance, which still name Maya on its inspection dashboard.
        var northReports = await new ReportService(new SignedInDatabase(fixture, owner), new CurrentUser { User = owner }, TimeProvider.System).DayAsync(place.North.Id, yesterday);
        Assert.Equal("Maya Santos", Assert.Single(northReports.Reports).ChildName);
        var inspection = await new InspectionService(new SignedInDatabase(fixture, owner), new CurrentUser { User = owner }, TimeProvider.System)
            .DashboardAsync(place.North.Id, yesterday, Today);
        Assert.Equal("Maya Santos", Assert.Single(inspection!.NotCheckedOut).ChildName);

        // Her family still sees North's report and observation.
        var family = Family(Parent(place));
        var report = (await family.ReportAsync(place.Maya.Id, yesterday))!;
        Assert.Equal("North", report.CentreName);
        Assert.Contains(report.Entries, e => e.Text == "Painted a rainbow at North.");
        var portfolio = (await new ObservationService(new SignedInDatabase(fixture, Parent(place)), new CurrentUser { User = Parent(place) }, TimeProvider.System, Links, family)
            .ForFamilyAsync(place.Maya.Id))!;
        Assert.Contains(portfolio.Observations, o => o.Text == "Counted the blocks to ten.");

        // East's tablet has her medication and her mother's unread message.
        var eastDay = await (await TabletStoreAsync(place)).LoadDayAsync();
        Assert.Contains(eastDay.Children, c => c.Id == place.Maya.Id);
        Assert.Equal("Salbutamol inhaler", Assert.Single(eastDay.Medications).Medication);
        Assert.Equal(1, eastDay.Unread![place.Maya.Id]);

        // The audit log has the move planned, and made by the mover.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var moveId = after.History[0].Id.ToString();
        var audit = await db.AuditLog.AsNoTracking().Where(e => e.EntityType == "ChildMove" && e.EntityId == moveId).OrderBy(e => e.Id).ToListAsync();
        Assert.Equal([(AuditAction.Added, "Olivia Owner"), (AuditAction.Modified, ChildMoving.ActorName)], audit.Select(e => (e.Action, e.ActorName)));
        Assert.Equal(["Move to another centre planned: Maya Santos", "Moved to another centre: Maya Santos"],
            audit.Select(e => Alaga.Web.Auditing.AuditWords.Describe(e.EntityType, e.Action, e.Changes, "Maya Santos").Summary));
        Assert.Equal([$"First day at the new centre: {tomorrow:yyyy-MM-dd}"], Alaga.Web.Auditing.AuditWords.Describe(audit[0].EntityType, audit[0].Action, audit[0].Changes, "Maya Santos").Details);
        Assert.Contains(await db.AuditLog.AsNoTracking().Where(e => e.EntityType == "Child" && e.EntityId == place.Maya.Id.ToString()).Select(e => e.ActorName).ToListAsync(),
            name => name == ChildMoving.ActorName);
    }

    /// <summary>A tablet at East, unlocked by Grace.</summary>
    private async Task<ServerClassroomStore> TabletStoreAsync(Place place)
    {
        var director = SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.East.Id, "Test director");
        var tablets = await TabletsForAsync(director);
        var credential = await tablets.RegisterAsync(place.East.Id, "Cubs tablet");
        await tablets.SetPinAsync(place.Grace.Id, "1357");
        var unlocked = await tablets.UnlockAsync((await tablets.IdentifyAsync(credential))!, place.Grace.Id, "1357");
        Assert.True(unlocked.Succeeded);
        var tablet = unlocked.Principal!;
        var database = new SignedInDatabase(fixture, tablet);
        var currentUser = new CurrentUser { User = tablet };
        return new ServerClassroomStore(database, currentUser, new AttendanceService(database, currentUser, TimeProvider.System), await TabletsForAsync(tablet));
    }

    private async Task<TabletService> TabletsForAsync(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, Hasher, TimeProvider.System);

    [Fact]
    public async Task AMoveForToday_IsMadeAtOnce_UnlessTheChildIsCheckedIn()
    {
        var place = await SavedPlaceAsync("Moves today");
        var owner = Owner(place);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var at = DateTimeOffset.UtcNow.AddMinutes(-1);
            db.AttendanceEvents.Add(new AttendanceEvent
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.North.Id, Kind = AttendanceKind.ChildCheckedIn,
                ChildId = place.Maya.Id, RoomId = place.Owls.Id, OccurredAtUtc = at, ReceivedAtUtc = at,
            });
            await db.SaveChangesAsync();
        }
        var today = Today;
        if (DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow.AddMinutes(-1), Toronto).DateTime) != today)
        {
            return; // The check-in landed on yesterday, just before midnight; the case doesn't arise.
        }
        Assert.Equal(["Maya Santos is checked in at North now. Check them out first, or choose a later day."],
            await Moves(owner).RecordAsync(place.Maya.Id, place.East.Id, place.Cubs.Id, today));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var at = DateTimeOffset.UtcNow;
            db.AttendanceEvents.Add(new AttendanceEvent
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.North.Id, Kind = AttendanceKind.ChildCheckedOut,
                ChildId = place.Maya.Id, OccurredAtUtc = at, ReceivedAtUtc = at,
            });
            await db.SaveChangesAsync();
        }
        Assert.Empty(await Moves(owner).RecordAsync(place.Maya.Id, place.East.Id, place.Cubs.Id, today));
        var moved = await ChildAsync(place);
        Assert.Equal((place.East.Id, (Guid?)place.Cubs.Id), (moved.CentreId, moved.RoomId));
        var made = Assert.Single((await Moves(owner).ForAsync(place.Maya.Id))!.History);
        Assert.Equal($"Moved from North to East (Cubs) on {ChildMoveRules.Day(today)}", made.Text);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var added = await db.AuditLog.AsNoTracking().SingleAsync(e => e.EntityType == "ChildMove" && e.EntityId == made.Id.ToString());
            Assert.Equal("Moved to another centre: Maya Santos", Alaga.Web.Auditing.AuditWords.Describe(added.EntityType, added.Action, added.Changes, "Maya Santos").Summary);
        }
    }

    [Fact]
    public async Task OnlySomeoneWhoManagesBothCentres_MovesAChild_AndAMoveIsMadeOrCancelledOnce()
    {
        var place = await SavedPlaceAsync("Move rules");
        var owner = Owner(place);
        var tomorrow = Today.AddDays(1);

        // A director of North only sees the moves but has no form, and is refused.
        var director = SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.North.Id, "Dana Director");
        var seen = (await Moves(director).ForAsync(place.Maya.Id))!;
        Assert.False(seen.CanMove);
        Assert.Empty(seen.Destinations);
        Assert.Equal([ChildMoveService.NotAllowed], await Moves(director).RecordAsync(place.Maya.Id, place.East.Id, place.Cubs.Id, tomorrow));
        // An educator at North sees them too; a director of East doesn't see Maya at all.
        Assert.NotNull(await Moves(SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.North.Id)).ForAsync(place.Maya.Id));
        var eastDirector = SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.East.Id);
        Assert.Null(await Moves(eastDirector).ForAsync(place.Maya.Id));
        Assert.Equal([ChildMoveService.NotFound], await Moves(eastDirector).RecordAsync(place.Maya.Id, place.East.Id, place.Cubs.Id, tomorrow));

        // The form's own checks.
        Assert.Equal(["Choose the centre the child moves to.", "Choose the room at the new centre.", "Enter the first day at the new centre."],
            await Moves(owner).RecordAsync(place.Maya.Id, null, null, null));
        Assert.Equal(["The child is already at that centre."], await Moves(owner).RecordAsync(place.Maya.Id, place.North.Id, place.Owls.Id, tomorrow));
        Assert.Equal(["The first day at the new centre can't be in the past."], await Moves(owner).RecordAsync(place.Maya.Id, place.East.Id, place.Cubs.Id, Today.AddDays(-1)));
        Assert.Equal(["Choose a room at the new centre."], await Moves(owner).RecordAsync(place.Maya.Id, place.East.Id, place.Owls.Id, tomorrow));

        // One move at a time; cancelled, another can be planned.
        Assert.Empty(await Moves(owner).RecordAsync(place.Maya.Id, place.East.Id, place.Cubs.Id, tomorrow));
        Assert.Equal([ChildMoveService.AlreadyPlanned], await Moves(owner).RecordAsync(place.Maya.Id, place.East.Id, place.Cubs.Id, tomorrow.AddDays(1)));
        var pending = (await Moves(owner).ForAsync(place.Maya.Id))!.Pending!;
        Assert.Equal(ChildMoveService.NotAllowed, await Moves(director).CancelAsync(pending.Id));
        Assert.Null(await Moves(owner).CancelAsync(pending.Id));
        Assert.Equal("That move was already cancelled.", await Moves(owner).CancelAsync(pending.Id));
        var cancelled = Assert.Single((await Moves(owner).ForAsync(place.Maya.Id))!.History);
        Assert.Equal($"Move from North to East on {ChildMoveRules.Day(tomorrow)} cancelled by Olivia Owner", cancelled.Text);
        await using (var audit = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var change = await audit.AuditLog.AsNoTracking().SingleAsync(e => e.EntityType == "ChildMove" && e.EntityId == cancelled.Id.ToString() && e.Action == AuditAction.Modified);
            Assert.Equal("Move to another centre cancelled: Maya Santos", Alaga.Web.Auditing.AuditWords.Describe(change.EntityType, change.Action, change.Changes, "Maya Santos").Summary);
        }
        Assert.Empty(await Moves(owner).RecordAsync(place.Maya.Id, place.East.Id, place.Cubs.Id, tomorrow.AddDays(1)));
        Assert.Equal(place.North.Id, (await ChildAsync(place)).CentreId);

        // The database refuses deleting a move, changing one, or making a cancelled one.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Contains("can't be deleted", await RefusedAsync(db, $"DELETE FROM ChildMoves WHERE Id = {cancelled.Id}"));
        Assert.Contains("CK_ChildMoves_MadeOrCancelled", await RefusedAsync(db, $"UPDATE ChildMoves SET MovedAtUtc = SYSDATETIMEOFFSET() WHERE Id = {cancelled.Id}"));
        Assert.Contains("only made or cancelled, once", await RefusedAsync(db, $"UPDATE ChildMoves SET CancelledByName = N'Someone else' WHERE Id = {cancelled.Id}"));
        var planned = (await Moves(owner).ForAsync(place.Maya.Id))!.Pending!;
        Assert.Contains("only made or cancelled, once", await RefusedAsync(db, $"UPDATE ChildMoves SET MovesOn = '2030-01-01' WHERE Id = {planned.Id}"));
        // Two moves waiting at once are refused by the database too.
        db.ChildMoves.Add(new ChildMove
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = place.Maya.Id, FromCentreId = place.North.Id,
            ToCentreId = place.East.Id, ToRoomId = place.Cubs.Id, MovesOn = tomorrow, RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Someone",
        });
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("IX_ChildMoves_OnePending", error.InnerException!.Message);
    }

    [Fact]
    public async Task AnotherOrganisation_SeesAndMakesNoneOfIt()
    {
        var place = await SavedPlaceAsync("Moves ours");
        var other = await SavedPlaceAsync("Moves theirs");
        Assert.Empty(await Moves(Owner(place)).RecordAsync(place.Maya.Id, place.East.Id, place.Cubs.Id, Today.AddDays(1)));

        var outsider = Owner(other);
        Assert.Null(await Moves(outsider).ForAsync(place.Maya.Id));
        Assert.Equal([ChildMoveService.NotFound], await Moves(outsider).RecordAsync(place.Maya.Id, other.East.Id, other.Cubs.Id, Today.AddDays(1)));
        // Their own child can't be moved into our centre.
        Assert.Equal(["That centre wasn't found."], await Moves(outsider).RecordAsync(other.Maya.Id, place.East.Id, place.Cubs.Id, Today.AddDays(1)));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Empty(await db.ChildMoves.Where(m => m.ChildId == place.Maya.Id).ToListAsync());
        Assert.Equal("That move wasn't found.", await Moves(outsider).CancelAsync(
            (await Moves(Owner(place)).ForAsync(place.Maya.Id))!.Pending!.Id));
    }

    private async Task<Child> ChildAsync(Place place)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        return await db.Children.AsNoTracking().SingleAsync(c => c.Id == place.Maya.Id);
    }

    private static async Task<string> RefusedAsync(AlagaDbContext db, FormattableString sql)
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlInterpolatedAsync(sql));
        return error.Message;
    }
}
