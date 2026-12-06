using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Announcements;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Alaga.Web.Safety;
using Alaga.Web.Schedule;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.5, task 5: the hazard register against SQL Server. The director records a hazard,
/// tells the families (an announcement, emailed to the guardian), adds an update and marks it
/// removed; each is recorded once where it should be, lands in the audit log, and can't be changed
/// or deleted. Educators, another centre's director and another organisation can't see or add to it.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class HazardDatabaseTests(AspireAppFixture fixture)
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    // Tuesday, January 12, 2027, 10:00 AM in Toronto: s. 24.3 is in force.
    private static readonly DateTimeOffset Now = TimesheetRules.UtcOf(new DateOnly(2027, 1, 12), new TimeOnly(10, 0), Toronto);

    /// <summary>A clock that starts at a set time and moves on a second each time it is read, so steps keep their order.</summary>
    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        private int reads;

        public override DateTimeOffset GetUtcNow() => now.AddSeconds(Interlocked.Increment(ref reads));
    }

    private sealed record Place(Organisation Organisation, Centre Centre, Centre West, string GuardianEmail);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now, TimeZoneId = "America/Toronto" };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now, TimeZoneId = "America/Toronto" };
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees", AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
        };
        var child = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
            FirstName = "Maya", LastName = "Santos", DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        var email = $"{Guid.NewGuid():N}@hazards.test";
        var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Ana Santos", Email = email, CreatedAtUtc = now };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west, room, child, contact);
        db.Add(new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = contact.Id,
            Relationship = "Parent", IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now,
        });
        await db.SaveChangesAsync();
        return new Place(organisation, centre, west, email);
    }

    private readonly SettableTime clock = new(Now);

    private HazardService Hazards(ClaimsPrincipal user, IEmailSender? email = null)
    {
        var database = new SignedInDatabase(fixture, user);
        var currentUser = new CurrentUser { User = user };
        var children = new ChildrenService(database, currentUser, clock, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        var family = new FamilyService(database, currentUser, children, Links, clock);
        var announcements = new AnnouncementService(database, currentUser, clock, family, email ?? new DevelopmentOutbox());
        return new HazardService(database, currentUser, clock, announcements);
    }

    private static ClaimsPrincipal Director(Place place) =>
        SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id, "Dana Director");

    private static HazardInput Gate(bool common = false) => new(
        "Outdoor play space, north gate", "The latch doesn't close on its own.", "A staff member stands at the gate; a new latch is ordered.",
        common, new DateOnly(2027, 1, 11));

    [Fact]
    public async Task TheDirector_RecordsAHazard_TellsTheFamilies_AndMarksItRemoved()
    {
        var place = await SavedPlaceAsync("Hazards");
        var outbox = new DevelopmentOutbox();
        var hazards = Hazards(Director(place), outbox);

        Assert.Equal(["It can't have been found in the future."],
            (await hazards.RecordAsync(place.Centre.Id, Gate() with { FoundOn = new DateOnly(2027, 1, 13) })).Problems);
        var (id, problems) = await hazards.RecordAsync(place.Centre.Id, Gate());
        Assert.Empty(problems);
        var (commonId, _) = await hazards.RecordAsync(place.Centre.Id,
            new HazardInput("Kitchen", "Cleaning products.", "Locked in the cabinet.", true, new DateOnly(2027, 1, 12)));

        var detail = await hazards.DetailAsync(id!.Value);
        Assert.Equal((HazardNotice.Due, false, "Dana Director"), (detail!.Notice, detail.Removed, detail.RecordedByName));
        Assert.StartsWith("We found a hazard at Hazards main.", detail.DraftNotice);
        Assert.Equal(HazardNotice.NotNeeded, (await hazards.DetailAsync(commonId!.Value))!.Notice);

        Assert.Equal(["Write what the families are told."], (await hazards.TellFamiliesAsync(id.Value, " ", "https://alaga.test/")).Problems);
        var (told, sent) = await hazards.TellFamiliesAsync(id.Value, detail.DraftNotice, "https://alaga.test/");
        Assert.Empty(told);
        Assert.Equal(1, sent!.Emails);
        Assert.Contains(outbox.Newest(), m => m.To == place.GuardianEmail && m.Subject.Contains("Hazard at Hazards main: Outdoor play space, north gate", StringComparison.Ordinal));
        Assert.Equal([HazardService.AlreadyTold], (await hazards.TellFamiliesAsync(id.Value, detail.DraftNotice, "https://alaga.test/")).Problems);

        Assert.Equal(["Say what was done."], await hazards.AddStepAsync(id.Value, HazardStepKind.Update, ""));
        Assert.Empty(await hazards.AddStepAsync(id.Value, HazardStepKind.Update, "Latch arrives Thursday."));
        Assert.Empty(await hazards.AddStepAsync(id.Value, HazardStepKind.Removed, "New self-closing latch fitted."));
        Assert.Equal([HazardService.AlreadyRemoved], await hazards.AddStepAsync(id.Value, HazardStepKind.Update, "More."));

        detail = await hazards.DetailAsync(id.Value);
        Assert.Equal((HazardNotice.Told, true), (detail!.Notice, detail.Removed));
        Assert.Equal("The families were told on January 12, 2027.", detail.NoticeText);
        Assert.Equal([HazardStepKind.FamiliesTold, HazardStepKind.Update, HazardStepKind.Removed], detail.History.Select(s => s.Kind));
        var list = await hazards.ListAsync(place.Centre.Id);
        Assert.Equal(["Kitchen"], list!.Open.Select(h => h.Location));
        Assert.Equal([(id.Value, (DateOnly?)new DateOnly(2027, 1, 12))], list.Removed.Select(h => (h.Id, h.RemovedOn)));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var audit = await db.AuditLog.Where(e => e.EntityType == "Hazard" || e.EntityType == "HazardStep").ToListAsync();
        var summaries = audit.Select(e => AuditWords.Describe(e.EntityType, e.Action, e.Changes, null).Summary).ToList();
        Assert.Contains("Hazard recorded: Outdoor play space, north gate", summaries);
        Assert.Contains("Hazard: Families told", summaries);
        Assert.Contains("Hazard: Removed", summaries);
        Assert.Contains(await db.Announcements.Where(a => a.CentreId == place.Centre.Id).Select(a => a.Title).ToListAsync(),
            t => t == "Hazard at Hazards main: Outdoor play space, north gate");

        // A second "families told" or "removed" is refused by the database too.
        db.HazardSteps.Add(new HazardStep
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, HazardId = id.Value,
            Kind = HazardStepKind.Removed, Note = "Again", RecordedAtUtc = Now, RecordedByName = "Dana Director",
        });
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.True(duplicate.InnerException is SqlException { Number: 2601 or 2627 });
        db.ChangeTracker.Clear();

        var step = await db.HazardSteps.FirstAsync(s => s.HazardId == id.Value);
        foreach (var (sql, key) in new[]
        {
            ("UPDATE Hazards SET Steps = 'Changed' WHERE Id = {0}", id.Value),
            ("DELETE FROM Hazards WHERE Id = {0}", commonId.Value),
            ("UPDATE HazardSteps SET Note = 'Changed' WHERE Id = {0}", step.Id),
            ("DELETE FROM HazardSteps WHERE Id = {0}", step.Id),
        })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, key));
            Assert.Equal(51000, error.Number);
        }
    }

    [Fact]
    public async Task OnlyTheCentresManagers_SeeAndAddToTheRegister()
    {
        var place = await SavedPlaceAsync("Hazards guarded");
        var other = await SavedPlaceAsync("Hazards elsewhere");
        var id = (await Hazards(Director(place)).RecordAsync(place.Centre.Id, Gate())).Id!.Value;
        foreach (var user in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Director, other.Centre.Id),
        })
        {
            var hazards = Hazards(user);
            Assert.Null(await hazards.ListAsync(place.Centre.Id));
            Assert.Null(await hazards.DetailAsync(id));
            Assert.Equal([HazardService.CentreNotFound], (await hazards.RecordAsync(place.Centre.Id, Gate())).Problems);
            Assert.Equal([HazardService.NotFound], (await hazards.TellFamiliesAsync(id, "Hello", null)).Problems);
            Assert.Equal([HazardService.NotFound], await hazards.AddStepAsync(id, HazardStepKind.Update, "Done"));
        }

        await using var otherDb = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await otherDb.Hazards.CountAsync(h => h.Id == id));
        otherDb.HazardSteps.Add(new HazardStep
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, HazardId = id,
            Kind = HazardStepKind.Update, Note = "Outsider", RecordedAtUtc = Now, RecordedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => otherDb.SaveChangesAsync());
    }
}
