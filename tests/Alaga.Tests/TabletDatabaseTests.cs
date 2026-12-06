using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Identity;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.2, task 4: classroom tablets and staff PINs through <see cref="TabletService"/> in
/// the real SQL Server. A credential that isn't the tablet's finds nothing; a PIN works only for
/// current staff of the tablet's centre; five wrong PINs lock that person out on that tablet;
/// revoking ends every session on it; and tablets stay inside their organisation.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class TabletDatabaseTests(AspireAppFixture fixture)
{
    private const string Pin = "2468";

    private sealed record Place(Organisation Organisation, Centre Centre, Centre OtherCentre, Room Room, Child Child, StaffMember Grace, StaffMember Elsewhere, StaffMember Left);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        Centre Centre(string centreName) => new() { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = centreName, CreatedAtUtc = now };
        var centre = Centre($"{name} main");
        var other = Centre($"{name} west");
        StaffMember Member(Centre at, string fullName, DateOnly? endDate = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = at.Id, FullName = fullName,
            Kind = StaffKind.Employee, EndDate = endDate, CreatedAtUtc = now,
        };
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
        };
        var child = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
            FirstName = "Maya", LastName = "Santos", DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, other, room, child,
            Member(centre, "Grace Mensah"), Member(other, "Jordan Lee"), Member(centre, "Sam Rivera", new DateOnly(2025, 1, 31)));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, other, room, child, place.Grace, place.Elsewhere, place.Left);
        await db.SaveChangesAsync();
        return place;
    }

    private static readonly IPasswordHasher<StaffMember> Hasher = new PasswordHasher<StaffMember>();

    private async Task<TabletService> ServiceForAsync(ClaimsPrincipal user, TimeProvider? time = null) =>
        new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, Hasher, time ?? TimeProvider.System);

    private Task<TabletService> DirectorOfAsync(Place place, TimeProvider? time = null) =>
        ServiceForAsync(SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Test director"), time);

    /// <summary>A director registers a tablet and sets PINs for all three staff members.</summary>
    private async Task<(TabletService Director, TabletIdentity Tablet, TabletAuthentication.DeviceCredential Credential)> RegisteredAsync(Place place, TimeProvider? time = null)
    {
        var director = await DirectorOfAsync(place, time);
        var credential = await director.RegisterAsync(place.Centre.Id, "  Busy Bees tablet ");
        foreach (var member in new[] { place.Grace, place.Elsewhere, place.Left })
        {
            await director.SetPinAsync(member.Id, Pin);
        }
        var tablet = await director.IdentifyAsync(credential);
        Assert.NotNull(tablet);
        return (director, tablet, credential);
    }

    [Fact]
    public async Task ARegisteredTablet_IsKnownByItsCredential_AndOnlyByIt()
    {
        var place = await SavedPlaceAsync("Tablets credential");
        var (director, tablet, credential) = await RegisteredAsync(place);

        Assert.Equal(new TabletIdentity(place.Organisation.Id, place.Centre.Id, place.Centre.Name, credential.TabletId, "Busy Bees tablet"), tablet);
        // The same ids with another secret, the right secret under another organisation, or nothing at all.
        Assert.Null(await director.IdentifyAsync(TabletAuthentication.DeviceCredential.New(place.Organisation.Id, credential.TabletId)));
        Assert.Null(await director.IdentifyAsync(credential with { OrganisationId = Guid.NewGuid() }));
        Assert.Null(await director.IdentifyAsync(null));

        // Only the hash of the secret is stored.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var stored = await db.ClassroomTablets.SingleAsync(t => t.Id == credential.TabletId);
        Assert.Equal(credential.SecretHash, stored.SecretHash);
        Assert.NotEqual(credential.Secret, stored.SecretHash);
    }

    [Fact]
    public async Task OnlyCurrentStaffOfTheCentre_WithAPin_CanUnlock()
    {
        var place = await SavedPlaceAsync("Tablets who");
        var (_, tablet, _) = await RegisteredAsync(place);
        var service = await DirectorOfAsync(place);

        Assert.Equal([new TabletStaff(place.Grace.Id, "Grace Mensah")], await service.StaffForAsync(tablet));

        var right = await service.UnlockAsync(tablet, place.Grace.Id, Pin);
        Assert.True(right.Succeeded);
        Assert.Equal(
            (place.Organisation.Id, tablet.TabletId, place.Grace.Id, place.Centre.Id, "Grace Mensah"),
            (AlagaClaims.OrganisationIdOf(right.Principal!), TabletClaims.TabletIdOf(right.Principal!), TabletClaims.StaffMemberIdOf(right.Principal!),
             TabletClaims.CentreIdOf(right.Principal!), AlagaClaims.DisplayNameOf(right.Principal!)));

        // Someone at the other centre, and someone who has left, can't unlock it even with their PIN.
        Assert.Equal("Choose your name from the list.", (await service.UnlockAsync(tablet, place.Elsewhere.Id, Pin)).Message);
        Assert.Equal("Choose your name from the list.", (await service.UnlockAsync(tablet, place.Left.Id, Pin)).Message);
        Assert.Equal("That PIN isn't right. Try again.", (await service.UnlockAsync(tablet, place.Grace.Id, "1357")).Message);
    }

    [Fact]
    public async Task FiveWrongPins_LockThatPersonOut_UntilADirectorClearsIt()
    {
        var place = await SavedPlaceAsync("Tablets lockout");
        var (director, tablet, _) = await RegisteredAsync(place);
        var other = await director.RegisterAsync(place.Centre.Id, "Tiny Steps tablet");
        var otherTablet = (await director.IdentifyAsync(other))!;

        for (var i = 1; i <= 4; i++)
        {
            Assert.Equal("That PIN isn't right. Try again.", (await director.UnlockAsync(tablet, place.Grace.Id, "0000")).Message);
        }
        Assert.Equal(TabletRules.LockedOutMessage, (await director.UnlockAsync(tablet, place.Grace.Id, "0000")).Message);
        // Locked out: even the right PIN isn't checked, on this tablet only.
        Assert.Equal(TabletRules.LockedOutMessage, (await director.UnlockAsync(tablet, place.Grace.Id, Pin)).Message);
        Assert.True((await director.UnlockAsync(otherTablet, place.Grace.Id, Pin)).Succeeded);

        var lockout = Assert.Single((await director.LoadAsync()).Single(c => c.CentreId == place.Centre.Id).Lockouts);
        Assert.Equal((tablet.TabletId, "Busy Bees tablet", place.Grace.Id, "Grace Mensah"), (lockout.TabletId, lockout.TabletName, lockout.StaffMemberId, lockout.StaffName));

        await director.ClearLockoutAsync(tablet.TabletId, place.Grace.Id);

        Assert.True((await director.UnlockAsync(tablet, place.Grace.Id, Pin)).Succeeded);
        Assert.Empty((await director.LoadAsync()).Single(c => c.CentreId == place.Centre.Id).Lockouts);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var outcomes = await db.TabletUnlocks.Where(u => u.TabletId == tablet.TabletId).OrderBy(u => u.OccurredAtUtc).Select(u => u.Outcome).ToListAsync();
        Assert.Equal(
            [.. Enumerable.Repeat(TabletUnlockOutcome.WrongPin, 5), TabletUnlockOutcome.WhileLockedOut, TabletUnlockOutcome.Cleared, TabletUnlockOutcome.Unlocked],
            outcomes);
    }

    [Fact]
    public async Task TheLockout_EndsBy_Itself_After15Minutes()
    {
        var place = await SavedPlaceAsync("Tablets lockout ends");
        var clock = new MovableTime(DateTimeOffset.UtcNow.AddHours(-1));
        var (director, tablet, _) = await RegisteredAsync(place, clock);
        for (var i = 1; i <= 5; i++)
        {
            await director.UnlockAsync(tablet, place.Grace.Id, "0000");
        }
        clock.Advance(TimeSpan.FromMinutes(14));
        Assert.Equal(TabletRules.LockedOutMessage, (await director.UnlockAsync(tablet, place.Grace.Id, Pin)).Message);

        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.True((await director.UnlockAsync(tablet, place.Grace.Id, Pin)).Succeeded);
    }

    [Fact]
    public async Task Revoking_EndsTheTablet_AndEverySessionOnIt()
    {
        var place = await SavedPlaceAsync("Tablets revoke");
        var (director, tablet, credential) = await RegisteredAsync(place);
        var session = (await director.UnlockAsync(tablet, place.Grace.Id, Pin)).Principal!;
        Assert.True(await director.IsSessionValidAsync(session));

        await director.RevokeAsync(tablet.TabletId);

        Assert.Null(await director.IdentifyAsync(credential));
        Assert.False(await director.IsSessionValidAsync(session));
        var row = (await director.LoadAsync()).Single(c => c.CentreId == place.Centre.Id).Tablets.Single();
        Assert.NotNull(row.RevokedAtUtc);
    }

    [Fact]
    public async Task RemovingAPin_EndsThatPersonsSession()
    {
        var place = await SavedPlaceAsync("Tablets pin removed");
        var (director, tablet, _) = await RegisteredAsync(place);
        var session = (await director.UnlockAsync(tablet, place.Grace.Id, Pin)).Principal!;

        await director.SetPinAsync(place.Grace.Id, null);

        Assert.False(await director.IsSessionValidAsync(session));
        Assert.Empty(await director.StaffForAsync(tablet));
    }

    [Fact]
    public async Task APin_IsStoredHashed_AndMustBeFourToSixDigits()
    {
        var place = await SavedPlaceAsync("Tablets pin");
        var director = await DirectorOfAsync(place);

        await Assert.ThrowsAsync<TabletRefusedException>(() => director.SetPinAsync(place.Grace.Id, "12"));
        await director.SetPinAsync(place.Grace.Id, Pin);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var hash = (await db.Staff.SingleAsync(s => s.Id == place.Grace.Id)).PinHash;
        Assert.NotNull(hash);
        Assert.DoesNotContain(Pin, hash);
        var entry = await db.AuditLog.SingleAsync(e => e.EntityType == "StaffMember" && e.EntityId == place.Grace.Id.ToString() && e.Action == AuditAction.Modified);
        Assert.Equal("Test director", entry.ActorName);
    }

    [Theory]
    [InlineData(Role.Educator)]
    [InlineData(Role.BillingAdmin)]
    public async Task OnlyManagers_RegisterTabletsAndSetPins(Role role)
    {
        var place = await SavedPlaceAsync($"Tablets by {role}");
        var someone = await ServiceForAsync(SignedInDatabase.Person(place.Organisation.Id, role, place.Centre.Id));

        await Assert.ThrowsAsync<TabletRefusedException>(() => someone.RegisterAsync(place.Centre.Id, "Mine"));
        await Assert.ThrowsAsync<TabletRefusedException>(() => someone.SetPinAsync(place.Grace.Id, Pin));
        Assert.Empty(await someone.LoadAsync());
    }

    [Fact]
    public async Task AttendanceOnATablet_NamesTheTabletAndWhoUnlockedIt()
    {
        var place = await SavedPlaceAsync("Tablets attendance");
        var (director, tablet, _) = await RegisteredAsync(place);
        var session = (await director.UnlockAsync(tablet, place.Grace.Id, Pin)).Principal!;
        var attendance = new AttendanceService(new SignedInDatabase(fixture, session), new CurrentUser { User = session }, TimeProvider.System);
        var input = new AttendanceInput(Guid.NewGuid(), place.Centre.Id, AttendanceKind.ChildCheckedIn, DateTimeOffset.UtcNow, ChildId: place.Child.Id, RoomId: place.Room.Id);

        Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(input)).Outcome);
        // The tablet works for its own centre only.
        Assert.Equal(AttendanceOutcome.Refused, (await attendance.RecordAsync(input with { EventId = Guid.NewGuid(), CentreId = place.OtherCentre.Id })).Outcome);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var stored = await db.AttendanceEvents.SingleAsync(e => e.Id == input.EventId);
        Assert.Equal((tablet.TabletId, place.Grace.Id, (Guid?)null), (stored.TabletId, stored.RecordedByStaffMemberId, stored.RecordedByUserId));
        var entry = await db.AuditLog.SingleAsync(e => e.EntityType == "AttendanceEvent" && e.EntityId == input.EventId.ToString());
        Assert.Equal("Grace Mensah on tablet Busy Bees tablet", entry.ActorName);
    }

    [Fact]
    public async Task EveryTry_IsInTheAuditLog_AsTheStaffMemberOnTheTablet()
    {
        var place = await SavedPlaceAsync("Tablets audited");
        var (director, tablet, _) = await RegisteredAsync(place);
        await director.UnlockAsync(tablet, place.Grace.Id, "0000");
        await director.UnlockAsync(tablet, place.Grace.Id, Pin);
        await director.RevokeAsync(tablet.TabletId);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var entries = await db.AuditLog.Where(e => e.OrganisationId == place.Organisation.Id).OrderBy(e => e.Id).ToListAsync();
        Assert.Equal(
            ["ClassroomTablet Added Test director", "TabletUnlock Added Grace Mensah on tablet Busy Bees tablet",
             "TabletUnlock Added Grace Mensah on tablet Busy Bees tablet", "ClassroomTablet Modified Test director"],
            entries.Where(e => e.EntityType is "ClassroomTablet" or "TabletUnlock").Select(e => $"{e.EntityType} {e.Action} {e.ActorName}"));
        // The PIN as a value of its own: four digits can turn up by chance inside a random ID, a hash
        // or a timestamp in the entries, which isn't the PIN being stored.
        var pinOnItsOwn = new System.Text.RegularExpressions.Regex($@"(?<![\w+/.:-]){Pin}(?![\w+/.:-])");
        Assert.DoesNotContain(entries, e => pinOnItsOwn.IsMatch(e.Changes));
        Assert.Matches(pinOnItsOwn, $"{{\"Pin\":{{\"new\":\"{Pin}\"}}}}");
        Assert.DoesNotMatch(pinOnItsOwn, $"\"9f3c{Pin}-1a2b\" \"AQAA{Pin}x/\" \"04:27:43.{Pin}000Z\" \"0a1a-{Pin}-4000\"");
    }

    // ---- Milestone 1.7, task 5: unlocking in the app with no connection ----

    private static DateTimeOffset ToTheSecond(DateTimeOffset at) => at.AddTicks(-(at.Ticks % TimeSpan.TicksPerSecond));

    [Fact]
    public async Task OfflinePins_AreTheCentresCurrentStaff_WithTheirHashes_AndThisTabletsTries()
    {
        var place = await SavedPlaceAsync("Tablets offline PINs");
        var (director, tablet, _) = await RegisteredAsync(place);
        var other = (await director.IdentifyAsync(await director.RegisterAsync(place.Centre.Id, "Tiny Steps tablet")))!;
        await director.UnlockAsync(tablet, place.Grace.Id, "0000");
        await director.UnlockAsync(tablet, place.Grace.Id, Pin);
        await director.UnlockAsync(other, place.Grace.Id, "0000");

        var pins = await director.OfflinePinsAsync(tablet);

        // Jordan works at the other centre and Sam has left: neither can unlock this tablet.
        var grace = Assert.Single(pins);
        Assert.Equal((place.Grace.Id, "Grace Mensah"), (grace.Id, grace.FullName));
        Assert.Equal(PasswordVerificationResult.Success, Hasher.VerifyHashedPassword(place.Grace, grace.PinHash, Pin));
        // Only this tablet's tries, as the lockout counts them.
        Assert.Equal([TabletUnlockOutcome.WrongPin, TabletUnlockOutcome.Unlocked], grace.Tries.Select(t => t.Outcome));
        Assert.All(grace.Tries, t => Assert.False(t.Offline));

        // A PIN removed is gone from the next copy.
        await director.SetPinAsync(place.Grace.Id, null);
        Assert.Empty(await director.OfflinePinsAsync(tablet));
    }

    [Fact]
    public async Task OfflineTries_AreRecordedOnce_WithTheirTimes_AndCountTowardTheLockout_ButAnOfflineUnlockDoesntEndARun()
    {
        var place = await SavedPlaceAsync("Tablets offline tries");
        // Registered an hour ago, so the tries below come after it.
        var clock = new MovableTime(DateTimeOffset.UtcNow.AddHours(-1));
        var (director, tablet, _) = await RegisteredAsync(place, clock);
        clock.Advance(TimeSpan.FromHours(1));
        var now = ToTheSecond(DateTimeOffset.UtcNow);
        OfflineTry Try(TabletUnlockOutcome outcome, int minutesAgo) => new(Guid.NewGuid(), place.Grace.Id, outcome, now.AddMinutes(-minutesAgo));
        List<OfflineTry> tries =
        [
            Try(TabletUnlockOutcome.WrongPin, 10), Try(TabletUnlockOutcome.WrongPin, 9), Try(TabletUnlockOutcome.WrongPin, 8),
            Try(TabletUnlockOutcome.WrongPin, 7), Try(TabletUnlockOutcome.Unlocked, 6),
        ];

        var first = await director.RecordOfflineTriesAsync(tablet, tries);
        Assert.Equal((5, 0, 0), (first.Recorded, first.AlreadyRecorded, first.Refused.Count));
        // Sent again when an answer was lost: nothing is stored twice.
        var again = await director.RecordOfflineTriesAsync(tablet, tries);
        Assert.Equal((0, 5, 0), (again.Recorded, again.AlreadyRecorded, again.Refused.Count));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var stored = await db.TabletUnlocks.Where(u => u.TabletId == tablet.TabletId).OrderBy(u => u.OccurredAtUtc).ToListAsync();
            Assert.Equal(tries.Select(t => (t.Id, t.Outcome, t.OccurredAtUtc, true)), stored.Select(u => (u.Id, u.Outcome, u.OccurredAtUtc, u.Offline)));
            Assert.All(stored, u => Assert.Equal((place.Centre.Id, place.Grace.Id), (u.CentreId, u.StaffMemberId)));
            var audit = await db.AuditLog.Where(e => e.EntityType == "TabletUnlock" && e.OrganisationId == place.Organisation.Id).ToListAsync();
            Assert.Equal(5, audit.Count);
            Assert.All(audit, e => Assert.Equal("Grace Mensah on tablet Busy Bees tablet", e.ActorName));
            Assert.All(audit, e => Assert.Contains("\"Offline\":{\"new\":true}", e.Changes, StringComparison.Ordinal));
        }

        // The tablet says Grace unlocked after four wrong PINs; the server doesn't take its word for
        // it, so one more wrong PIN online is her fifth in a row.
        Assert.Equal(TabletRules.LockedOutMessage, (await director.UnlockAsync(tablet, place.Grace.Id, "0000")).Message);
        Assert.Equal(TabletRules.LockedOutMessage, (await director.UnlockAsync(tablet, place.Grace.Id, Pin)).Message);
        Assert.Single((await director.LoadAsync()).Single(c => c.CentreId == place.Centre.Id).Lockouts);
    }

    [Fact]
    public async Task OfflineTries_ThatCantHaveHappenedOnThisTablet_AreRefused()
    {
        var place = await SavedPlaceAsync("Tablets offline refused");
        var elsewhere = await SavedPlaceAsync("Tablets offline refused, other organisation");
        var clock = new MovableTime(DateTimeOffset.UtcNow.AddHours(-1));
        var (director, tablet, _) = await RegisteredAsync(place, clock);
        clock.Advance(TimeSpan.FromHours(1));
        var now = clock.GetUtcNow();
        var good = new OfflineTry(Guid.NewGuid(), place.Grace.Id, TabletUnlockOutcome.WrongPin, now.AddMinutes(-1));
        List<OfflineTry> bad =
        [
            good with { Id = Guid.NewGuid(), StaffMemberId = place.Elsewhere.Id }, // another centre's staff
            good with { Id = Guid.NewGuid(), StaffMemberId = elsewhere.Grace.Id }, // another organisation's
            good with { Id = Guid.NewGuid(), StaffMemberId = Guid.NewGuid() },
            good with { Id = Guid.NewGuid(), Outcome = TabletUnlockOutcome.Cleared }, // only a director clears
            good with { Id = Guid.NewGuid(), OccurredAtUtc = now.AddHours(1) },
            good with { Id = Guid.NewGuid(), OccurredAtUtc = now.AddDays(-2) }, // before the tablet was registered
            good with { Id = Guid.Empty },
        ];

        var result = await director.RecordOfflineTriesAsync(tablet, [good, .. bad]);

        Assert.Equal(1, result.Recorded);
        Assert.Equal(bad.Select(b => b.Id), result.Refused);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            Assert.Equal([good.Id], await db.TabletUnlocks.Where(u => u.TabletId == tablet.TabletId).Select(u => u.Id).ToListAsync());
        }

        var tooMany = Enumerable.Range(0, TabletService.MaxOfflineTries + 1).Select(_ => good with { Id = Guid.NewGuid() }).ToList();
        Assert.Equal("Send at most 200 tries at a time.",
            (await Assert.ThrowsAsync<TabletRefusedException>(() => director.RecordOfflineTriesAsync(tablet, tooMany))).Message);
    }

    [Fact]
    public async Task Unlocks_CantBeChangedOrDeleted()
    {
        var place = await SavedPlaceAsync("Tablets append-only");
        var (director, tablet, _) = await RegisteredAsync(place);
        await director.UnlockAsync(tablet, place.Grace.Id, "0000");

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var update = await Assert.ThrowsAsync<SqlException>(() =>
            db.Database.ExecuteSqlAsync($"UPDATE TabletUnlocks SET Outcome = 'Unlocked' WHERE TabletId = {tablet.TabletId}"));
        var delete = await Assert.ThrowsAsync<SqlException>(() =>
            db.Database.ExecuteSqlAsync($"DELETE FROM TabletUnlocks WHERE TabletId = {tablet.TabletId}"));

        Assert.Contains("append-only", update.Message);
        Assert.Contains("append-only", delete.Message);
    }

    [Fact]
    public async Task AnotherOrganisation_SeesNoTabletsOrUnlocks_EvenWithoutTheQueryFilter()
    {
        var a = await SavedPlaceAsync("Organisation A (tablets)");
        var b = await SavedPlaceAsync("Organisation B (tablets)");
        var (director, tablet, _) = await RegisteredAsync(a);
        await director.UnlockAsync(tablet, a.Grace.Id, Pin);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(b.Organisation.Id));

        Assert.False(await db.ClassroomTablets.IgnoreQueryFilters([AlagaDbContext.TenantFilter]).AnyAsync(t => t.Id == tablet.TabletId));
        Assert.False(await db.TabletUnlocks.IgnoreQueryFilters([AlagaDbContext.TenantFilter]).AnyAsync(u => u.TabletId == tablet.TabletId));
        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM ClassroomTablets WHERE Id = {tablet.TabletId}").SingleAsync());
        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM TabletUnlocks WHERE TabletId = {tablet.TabletId}").SingleAsync());

        // B's director can't revoke or clear A's tablet.
        var other = await DirectorOfAsync(b);
        await Assert.ThrowsAsync<TabletRefusedException>(() => other.RevokeAsync(tablet.TabletId));
        await Assert.ThrowsAsync<TabletRefusedException>(() => other.ClearLockoutAsync(tablet.TabletId, a.Grace.Id));
    }

    [Fact]
    public async Task SavingATabletIntoAnotherOrganisation_IsRefused()
    {
        var a = await SavedPlaceAsync("Organisation A (refused tablet)");
        var b = await SavedPlaceAsync("Organisation B (refused tablet)");

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(b.Organisation.Id));
        db.ClassroomTablets.Add(new ClassroomTablet
        {
            Id = Guid.NewGuid(), OrganisationId = a.Organisation.Id, CentreId = a.Centre.Id, Name = "Intruder",
            SecretHash = new byte[32], RegisteredAtUtc = DateTimeOffset.UtcNow,
        });

        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task AnUnlock_CantPointAtAnotherCentresTablet()
    {
        var place = await SavedPlaceAsync("Tablets keys");
        var (_, tablet, _) = await RegisteredAsync(place);

        // System scope skips the save check, so this tests the database's own foreign key.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.TabletUnlocks.Add(new TabletUnlock
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.OtherCentre.Id, TabletId = tablet.TabletId,
            StaffMemberId = place.Elsewhere.Id, Outcome = TabletUnlockOutcome.Unlocked, OccurredAtUtc = DateTimeOffset.UtcNow,
        });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("FK_TabletUnlocks_ClassroomTablets_CentreId_TabletId", error.InnerException?.Message);
    }

    /// <summary>A clock the test moves forward.</summary>
    private sealed class MovableTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset now = start;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan by) => now += by;
    }
}
