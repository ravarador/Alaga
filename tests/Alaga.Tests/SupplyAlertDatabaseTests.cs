using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Alaga.Web.Reports;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.3, task 5: supply alerts reach the family right away, against SQL Server. An alert
/// goes, once, to the guardians who may see the child's records, by email and on their page; a
/// guardian under a "may not pick up" restriction gets nothing; a correction goes as a change; a
/// removed alert leaves the page. The tests use a day in the past, so the web app's own send,
/// which only sends alerts received in the last 12 hours, never touches them.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class SupplyAlertDatabaseTests(AspireAppFixture fixture)
{
    /// <summary>A Thursday in Toronto: 9:00 local is 14:00 UTC.</summary>
    private static DateTimeOffset At(int hour, int minute = 0) => new(2026, 11, 19, hour + 5, minute, 0, TimeSpan.Zero);

    private sealed record Place(Organisation Organisation, Centre Centre, Room Room, Child Maya, AlagaUser MayasMother, AlagaUser MayasFather);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} centre", CreatedAtUtc = now };
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Tiny Steps",
            AgeGroup = AgeGroup.Infant, LicensedCapacity = 10, CreatedAtUtc = now,
        };
        var maya = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
            FirstName = "Maya", LastName = "Santos", DateOfBirth = new DateOnly(2025, 9, 14), CreatedAtUtc = now,
        };
        AlagaUser User(string display) => new()
        {
            Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@alerts.test", Email = $"{Guid.NewGuid():N}@alerts.test",
            DisplayName = display, CreatedAtUtc = now,
        };
        var mother = User("Ana Santos");
        var father = User("Daniel Santos");
        Contact ContactFor(AlagaUser? user, string fullName, string? email) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = fullName, Email = email, UserId = user?.Id, CreatedAtUtc = now,
        };
        var ana = ContactFor(mother, "Ana Santos", "ana@family.test");
        var daniel = ContactFor(father, "Daniel Santos", "daniel@family.test");
        var neighbour = ContactFor(null, "Ben Okafor", "ben@family.test");
        ChildContact Link(Contact contact, bool guardian, PickupPermission pickup) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = maya.Id, ContactId = contact.Id,
            Relationship = "Family", IsGuardian = guardian, Pickup = pickup, CreatedAtUtc = now,
            PickupNote = pickup == PickupPermission.MayNotPickUp ? "Court order of March 3, 2026." : null,
        };

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Users.AddRange(mother, father);
        db.AddRange(organisation, centre, room, maya, ana, daniel, neighbour);
        db.AddRange(
            Link(ana, guardian: true, PickupPermission.MayPickUp),
            // A guardian under a court order: no alert, by email or on their page.
            Link(daniel, guardian: true, PickupPermission.MayNotPickUp),
            // Not a guardian: no alert.
            Link(neighbour, guardian: false, PickupPermission.MayPickUp));
        await db.SaveChangesAsync();

        var educator = Person(organisation.Id, centre.Id, Role.Educator);
        var attendance = new AttendanceService(new SignedInDatabase(fixture, educator), new CurrentUser { User = educator }, TimeProvider.System);
        Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(new AttendanceInput(
            Guid.NewGuid(), centre.Id, AttendanceKind.ChildCheckedIn, At(8), ChildId: maya.Id, RoomId: room.Id))).Outcome);
        return new Place(organisation, centre, room, maya, mother, father);
    }

    private static ClaimsPrincipal Person(Guid organisationId, Guid centreId, Role role, Guid? userId = null)
    {
        var person = SignedInDatabase.Person(organisationId, role, role is Role.Owner or Role.Parent ? null : centreId);
        if (userId is { } id)
        {
            var identity = (ClaimsIdentity)person.Identity!;
            identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
        }
        return person;
    }

    /// <summary>Records an entry as an educator would, with the server's clock at <paramref name="now"/>.</summary>
    private async Task<Guid> RecordAsync(Place place, DateTimeOffset now, ReportEntryKind kind, Supply? supply = null, string? text = null, Guid? replaces = null)
    {
        var educator = Person(place.Organisation.Id, place.Centre.Id, Role.Educator);
        var wake = new SupplyAlertWake();
        var reports = new ReportService(new SignedInDatabase(fixture, educator), new CurrentUser { User = educator }, new FixedTime(now), supplyAlerts: wake);
        var input = new ReportEntryInput(Guid.NewGuid(), place.Centre.Id, place.Maya.Id, kind, now, ReplacesEntryId: replaces, Supply: supply, Text: text);
        Assert.Equal(AttendanceOutcome.Stored, (await reports.RecordAsync(input)).Outcome);
        // Saving a supply alert wakes the send at once; other entries don't.
        Assert.Equal(kind == ReportEntryKind.SupplyAlert, wake.WaitAsync(TimeSpan.Zero, CancellationToken.None).Result);
        return input.EntryId;
    }

    private async Task<int> SendAsync(DevelopmentOutbox outbox, DateTimeOffset now) =>
        await SupplyAlertSending.SendDueAsync(await fixture.DatabaseOptionsAsync(), outbox, new FixedTime(now), "https://alaga.test", NullLogger.Instance);

    private static List<EmailMessage> Mine(DevelopmentOutbox outbox, Place place) =>
        outbox.Newest().Where(m => m.Body.Contains(place.Centre.Name, StringComparison.Ordinal)).ToList();

    private FamilyService FamilyFor(ClaimsPrincipal user, DateTimeOffset now)
    {
        var database = new SignedInDatabase(fixture, user);
        var currentUser = new CurrentUser { User = user };
        var links = new PhotoLinks(new EphemeralDataProtectionProvider(), TimeProvider.System);
        return new FamilyService(database, currentUser,
            new ChildrenService(database, currentUser, TimeProvider.System, links, new FileSystemPhotoStore(Path.GetTempPath())), links, new FixedTime(now));
    }

    [Fact]
    public async Task AnAlert_GoesToTheFamilyRightAway_ByEmailAndOnTheirPage_Once()
    {
        var place = await SavedPlaceAsync("Alerts right away");
        var outbox = new DevelopmentOutbox();
        var alertId = await RecordAsync(place, At(15, 5), ReportEntryKind.SupplyAlert, Supply.Diapers, "Size 4, please.");
        await RecordAsync(place, At(15, 6), ReportEntryKind.Note, text: "A great day.");

        Assert.True(await SendAsync(outbox, At(15, 5)) >= 1);

        var email = Assert.Single(Mine(outbox, place));
        Assert.Equal("ana@family.test", email.To);
        Assert.Equal("Supply alert for Maya", email.Subject);
        Assert.Contains("Please bring diapers. Size 4, please.", email.Body, StringComparison.Ordinal);
        Assert.Equal($"https://alaga.test/app/family/{place.Maya.Id}", email.Link);

        var mother = FamilyFor(Person(place.Organisation.Id, place.Centre.Id, Role.Parent, place.MayasMother.Id), At(16));
        var shown = Assert.Single(await mother.SupplyAlertsAsync(place.Maya.Id));
        Assert.Equal((alertId, "Please bring diapers. Size 4, please."), (shown.EntryId, shown.Text));
        Assert.Equal(new DateTime(2026, 11, 19, 15, 5, 0), shown.AskedAt.DateTime);
        // The guardian under a court order sees nothing.
        Assert.Empty(await FamilyFor(Person(place.Organisation.Id, place.Centre.Id, Role.Parent, place.MayasFather.Id), At(16))
            .SupplyAlertsAsync(place.Maya.Id));

        // Sending again sends nothing new.
        await SendAsync(outbox, At(15, 6));
        Assert.Single(Mine(outbox, place));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var row = await db.SupplyAlertSends.SingleAsync(s => s.ChildId == place.Maya.Id);
        Assert.Equal((alertId, 1, At(15, 5)), (row.ReportEntryId, row.EmailCount, row.SentAtUtc));
        var audit = await db.AuditLog.Where(a => a.EntityType == "SupplyAlertSend" && a.EntityId == row.Id.ToString()).SingleAsync();
        Assert.Equal(SupplyAlertSending.ActorName, audit.ActorName);

        // A week later it's off the page.
        var weekLater = At(15, 5) + FamilyService.SupplyAlertsShownFor + TimeSpan.FromMinutes(1);
        Assert.Empty(await FamilyFor(Person(place.Organisation.Id, place.Centre.Id, Role.Parent, place.MayasMother.Id), weekLater)
            .SupplyAlertsAsync(place.Maya.Id));
    }

    [Fact]
    public async Task ACorrection_GoesAsAChange_AndARemovedAlert_LeavesThePage()
    {
        var place = await SavedPlaceAsync("Alerts corrected");
        var outbox = new DevelopmentOutbox();
        var mother = FamilyFor(Person(place.Organisation.Id, place.Centre.Id, Role.Parent, place.MayasMother.Id), At(16));
        var wipes = await RecordAsync(place, At(15), ReportEntryKind.SupplyAlert, Supply.Wipes);
        await SendAsync(outbox, At(15));

        var cream = await RecordAsync(place, At(15, 10), ReportEntryKind.SupplyAlert, Supply.Cream, replaces: wipes);
        await SendAsync(outbox, At(15, 10));
        Assert.Equal(["Supply alert for Maya", "Changed supply alert for Maya"], Mine(outbox, place).Select(m => m.Subject).Reverse());
        Assert.Equal(["Please bring diaper cream."], (await mother.SupplyAlertsAsync(place.Maya.Id)).Select(a => a.Text));

        await RecordAsync(place, At(15, 20), ReportEntryKind.Removed, replaces: cream);
        Assert.Empty(await mother.SupplyAlertsAsync(place.Maya.Id));

        // An alert removed before the send ran is never sent.
        var mistake = await RecordAsync(place, At(15, 30), ReportEntryKind.SupplyAlert, Supply.Formula);
        await RecordAsync(place, At(15, 31), ReportEntryKind.Removed, replaces: mistake);
        await SendAsync(outbox, At(15, 31));
        Assert.Equal(2, Mine(outbox, place).Count);
        Assert.Empty(await mother.SupplyAlertsAsync(place.Maya.Id));
    }

    [Fact]
    public async Task AnAlertOlderThanTwelveHours_IsntSent()
    {
        var place = await SavedPlaceAsync("Alerts stale");
        var outbox = new DevelopmentOutbox();
        await RecordAsync(place, At(9), ReportEntryKind.SupplyAlert, Supply.Clothes);

        await SendAsync(outbox, At(9) + SupplyAlertSending.MaxAge + TimeSpan.FromMinutes(1));

        Assert.Empty(Mine(outbox, place));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.False(await db.SupplyAlertSends.AnyAsync(s => s.ChildId == place.Maya.Id));
    }

    [Fact]
    public async Task AnotherOrganisation_SeesAndWritesNoneOfTheSentAlerts()
    {
        var place = await SavedPlaceAsync("Alerts mine");
        var other = await SavedPlaceAsync("Alerts theirs");
        var outbox = new DevelopmentOutbox();
        var alert = await RecordAsync(place, At(15), ReportEntryKind.SupplyAlert, Supply.Diapers);
        await SendAsync(outbox, At(15));
        await using (var mine = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            Assert.True(await mine.SupplyAlertSends.AnyAsync(s => s.ReportEntryId == alert));
        }

        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await theirs.SupplyAlertSends.IgnoreQueryFilters().CountAsync(s => s.ChildId == place.Maya.Id));
        // A parent of another family sees nothing.
        Assert.Empty(await FamilyFor(Person(other.Organisation.Id, other.Centre.Id, Role.Parent, other.MayasMother.Id), At(16))
            .SupplyAlertsAsync(place.Maya.Id));

        // Writing a row for the other organisation is refused.
        theirs.SupplyAlertSends.Add(new SupplyAlertSend
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ChildId = place.Maya.Id,
            ReportEntryId = alert, SentAtUtc = At(15), EmailCount = 0,
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => theirs.SaveChangesAsync());
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
