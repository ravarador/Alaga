using System.Globalization;
using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Medications;
using Alaga.Web.Photos;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.6, task 5: medication doses against SQL Server. Staff log a dose for a child checked
/// in that day, against an authorization that covers the day and isn't ended; otherwise it is
/// blocked. Sending twice stores once. The family and the office see each dose under its
/// authorization. Doses are never changed or deleted, even in the database; another organisation
/// sees and writes none; each dose is in the audit log.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class MedicationDoseDatabaseTests(AspireAppFixture fixture)
{
    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private sealed record Place(Organisation Organisation, Centre Centre, Room Room, Child Maya, Child Leo, AlagaUser Ana);

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Toronto).DateTime);

    /// <summary>Now, to the second: what the tablet sends.</summary>
    private static DateTimeOffset Now()
    {
        var now = DateTimeOffset.UtcNow;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
    }

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} centre", CreatedAtUtc = now };
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 10, CreatedAtUtc = now,
        };
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        var email = $"{Guid.NewGuid():N}@doses.test";
        var ana = new AlagaUser { Id = Guid.NewGuid(), UserName = email, Email = email, DisplayName = "Ana Santos", CreatedAtUtc = now };
        var place = new Place(organisation, centre, room, Child("Maya", "Santos"), Child("Leo", "Okafor"), ana);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Users.Add(ana);
        db.AddRange(organisation, centre, room, place.Maya, place.Leo);
        var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Ana Santos", UserId = ana.Id, CreatedAtUtc = now };
        db.Add(contact);
        foreach (var child in new[] { place.Maya, place.Leo })
        {
            db.Add(new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = contact.Id,
                Relationship = "Mother", IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now,
            });
        }
        await db.SaveChangesAsync();
        return place;
    }

    private static ClaimsPrincipal Staff(Place place, Role role, string? name = null) =>
        SignedInDatabase.Person(place.Organisation.Id, role, role is Role.Owner ? null : place.Centre.Id, name);

    private static ClaimsPrincipal Parent(Place place)
    {
        var person = SignedInDatabase.Person(place.Organisation.Id, Role.Parent, centreId: null, "Ana Santos");
        var identity = (ClaimsIdentity)person.Identity!;
        identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, place.Ana.Id.ToString()));
        return person;
    }

    private MedicationService MedicationsFor(ClaimsPrincipal user)
    {
        var database = new SignedInDatabase(fixture, user);
        var currentUser = new CurrentUser { User = user };
        var children = new ChildrenService(database, currentUser, TimeProvider.System, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        return new MedicationService(database, currentUser, TimeProvider.System, new FamilyService(database, currentUser, children, Links, TimeProvider.System));
    }

    private async Task CheckInAsync(Place place, Child child)
    {
        var user = Staff(place, Role.Educator);
        var attendance = new AttendanceService(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System);
        Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(new AttendanceInput(
            Guid.NewGuid(), place.Centre.Id, AttendanceKind.ChildCheckedIn, Now().AddMinutes(-1), ChildId: child.Id, RoomId: place.Room.Id))).Outcome);
    }

    /// <summary>The guardian authorizes a medication from <paramref name="startsIn"/> days from today, for a week; its id.</summary>
    private async Task<Guid> AuthorizedAsync(Place place, Child child, string medication, int startsIn = 0)
    {
        var family = MedicationsFor(Parent(place));
        Assert.Null(await family.AuthorizeAsync(child.Id, new MedicationAuthorizationInput(
            medication, "5 mL", [new TimeOnly(9, 0)], null, Today.AddDays(startsIn), Today.AddDays(startsIn + 6)), "Ana Santos", true));
        return (await family.ForFamilyAsync(child.Id))!.Authorizations.Single(m => m.Medication == medication).Id;
    }

    [Fact]
    public async Task ADose_IsStoredOnce_AndShowsUnderItsAuthorization_ForTheFamilyAndTheOffice()
    {
        var place = await SavedPlaceAsync("Doses given");
        await CheckInAsync(place, place.Maya);
        var amoxicillin = await AuthorizedAsync(place, place.Maya, "Amoxicillin");
        var liam = Staff(place, Role.Educator, "Liam Fraser");
        var educator = MedicationsFor(liam);
        var dose = new MedicationDoseRecord(Guid.NewGuid(), place.Maya.Id, amoxicillin, Now(), "  Took it all ");

        Assert.Null(await educator.RecordDoseAsync(place.Centre.Id, dose));
        // Sent again, as a tablet retrying: stored once. The same id with other details is refused.
        Assert.Null(await educator.RecordDoseAsync(place.Centre.Id, dose));
        Assert.Equal("Another dose was already stored with this id.",
            await educator.RecordDoseAsync(place.Centre.Id, dose with { Note = "Spat some out" }));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var stored = await db.MedicationDoses.SingleAsync(d => d.ChildId == place.Maya.Id);
            Assert.Equal((dose.Id, amoxicillin, dose.GivenAtUtc, "Took it all", "Liam Fraser"),
                (stored.Id, stored.AuthorizationId, stored.GivenAtUtc, stored.Note, stored.RecordedByName));
        }

        var expected = $"{TimeZoneInfo.ConvertTime(dose.GivenAtUtc, Toronto).ToString("dddd, MMMM d 'at' h:mm tt", CultureInfo.InvariantCulture)}, by Liam Fraser";
        var family = (await MedicationsFor(Parent(place)).ForFamilyAsync(place.Maya.Id))!.Authorizations.Single();
        Assert.Equal([(expected, (string?)"Took it all")], family.Doses.Select(d => (d.Text, d.Note)));
        var office = (await MedicationsFor(Staff(place, Role.Director)).ForChildAsync(place.Maya.Id))!.Authorizations.Single();
        Assert.Equal([expected], office.Doses.Select(d => d.Text));

        var dana = Staff(place, Role.Director, "Dana Director");
        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, dana), new CurrentUser { User = dana }).PageAsync(null);
        var given = Assert.Single(lines, l => l.Summary.StartsWith("Medication given:", StringComparison.Ordinal));
        Assert.Equal("Medication given: Maya Santos, Amoxicillin", given.Summary);
        Assert.Contains("Note: Took it all", given.Details);
        Assert.Equal("Liam Fraser", given.Who);
    }

    [Fact]
    public async Task WithNoAuthorizationForTheDay_ADoseIsBlocked()
    {
        var place = await SavedPlaceAsync("Doses blocked");
        await CheckInAsync(place, place.Maya);
        var ended = await AuthorizedAsync(place, place.Maya, "Amoxicillin");
        Assert.Null(await MedicationsFor(Staff(place, Role.Director)).EndAsync(ended));
        var later = await AuthorizedAsync(place, place.Maya, "Salbutamol", startsIn: 1);
        var leos = await AuthorizedAsync(place, place.Leo, "Cetirizine");
        var educator = MedicationsFor(Staff(place, Role.Educator));
        var blocked = $"No medication is authorized for Maya on {Today.ToString("MMMM d", CultureInfo.InvariantCulture)}: "
            + "give medication only with a guardian's written authorization.";
        MedicationDoseRecord Dose(Guid authorization) => new(Guid.NewGuid(), place.Maya.Id, authorization, Now());

        // None at all, an ended one, one that starts tomorrow, and another child's.
        foreach (var authorization in new[] { Guid.NewGuid(), ended, later, leos })
        {
            Assert.Equal(blocked, await educator.RecordDoseAsync(place.Centre.Id, Dose(authorization)));
        }
        // Leo has an authorization but isn't checked in today.
        Assert.Equal($"Leo wasn't checked in on {Today.ToString("MMMM d", CultureInfo.InvariantCulture)}, so a dose can't be logged for that day.",
            await educator.RecordDoseAsync(place.Centre.Id, new MedicationDoseRecord(Guid.NewGuid(), place.Leo.Id, leos, Now())));
        var current = await AuthorizedAsync(place, place.Maya, "Ibuprofen");
        Assert.Equal("The dose's time is later than now. Check the time, or the device's clock.",
            await educator.RecordDoseAsync(place.Centre.Id, Dose(current) with { GivenAtUtc = Now().AddHours(1) }));
        Assert.Equal("The note is longer than 500 characters.",
            await educator.RecordDoseAsync(place.Centre.Id, Dose(current) with { Note = new string('a', 501) }));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal(0, await db.MedicationDoses.CountAsync(d => d.CentreId == place.Centre.Id));
    }

    [Fact]
    public async Task Doses_AreNeverChangedOrDeleted_AndAnotherOrganisationSeesAndWritesNone()
    {
        var place = await SavedPlaceAsync("Doses ours");
        var other = await SavedPlaceAsync("Doses theirs");
        await CheckInAsync(place, place.Maya);
        var amoxicillin = await AuthorizedAsync(place, place.Maya, "Amoxicillin");
        var dose = new MedicationDoseRecord(Guid.NewGuid(), place.Maya.Id, amoxicillin, Now());
        Assert.Null(await MedicationsFor(Staff(place, Role.Educator)).RecordDoseAsync(place.Centre.Id, dose));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            foreach (FormattableString sql in new FormattableString[]
            {
                $"UPDATE MedicationDoses SET Note = N'Changed' WHERE Id = {dose.Id}",
                $"DELETE FROM MedicationDoses WHERE Id = {dose.Id}",
            })
            {
                var refused = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync(sql));
                Assert.Equal(51000, refused.Number);
                Assert.Contains("append-only", refused.Message);
            }
        }

        var outsider = MedicationsFor(Staff(other, Role.Director));
        Assert.Equal("You can't log medication at this centre.",
            await outsider.RecordDoseAsync(place.Centre.Id, dose with { Id = Guid.NewGuid() }));
        // Through their own centre, Maya and her authorization aren't there.
        Assert.Equal("That child isn't at this centre.",
            await outsider.RecordDoseAsync(other.Centre.Id, dose with { Id = Guid.NewGuid() }));
        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await theirs.MedicationDoses.IgnoreQueryFilters().CountAsync(d => d.ChildId == place.Maya.Id));
        // Like every append-only table here, a delete is refused outright, whoever sends it.
        await Assert.ThrowsAsync<SqlException>(() => theirs.Database.ExecuteSqlAsync($"DELETE FROM MedicationDoses WHERE Id = {dose.Id}"));
        await using var ours = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal(1, await ours.MedicationDoses.CountAsync(d => d.Id == dose.Id && d.Note == null));
    }
}
