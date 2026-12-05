using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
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
/// Milestone 1.6, task 4: medication authorizations against SQL Server. A guardian who may pick the
/// child up authorizes a medication, with the amount, times and dates, by typing their name; the
/// centre's staff see it on the child's record and a director ends it; nothing else about it ever
/// changes, and it is never deleted, even in the database; another organisation sees and writes
/// none of it; and every step is in the audit log.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class MedicationDatabaseTests(AspireAppFixture fixture)
{
    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    /// <summary>Maya's guardians: Ana (mother, may pick up) and Daniel (may not). Bea is a neighbour, not a guardian. Tunde is Leo's father.</summary>
    private sealed record Place(Organisation Organisation, Centre Centre, Child Maya, Child Leo, AlagaUser Ana, AlagaUser Daniel, AlagaUser Bea, AlagaUser Tunde);

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Toronto).DateTime);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} centre", CreatedAtUtc = now };
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id,
            FirstName = first, LastName = last, DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        AlagaUser User(string displayName)
        {
            var email = $"{Guid.NewGuid():N}@medication.test";
            return new() { Id = Guid.NewGuid(), UserName = email, Email = email, DisplayName = displayName, CreatedAtUtc = now };
        }
        var place = new Place(organisation, centre, Child("Maya", "Santos"), Child("Leo", "Okafor"),
            User("Ana Santos"), User("Daniel Santos"), User("Bea Martin"), User("Tunde Okafor"));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Users.AddRange(place.Ana, place.Daniel, place.Bea, place.Tunde);
        db.AddRange(organisation, centre, place.Maya, place.Leo);
        foreach (var (child, user, relationship, guardian, pickup) in new[]
        {
            (place.Maya, place.Ana, "Mother", true, PickupPermission.MayPickUp),
            (place.Maya, place.Daniel, "Father", true, PickupPermission.MayNotPickUp),
            (place.Maya, place.Bea, "Neighbour", false, PickupPermission.MayPickUp),
            (place.Leo, place.Tunde, "Father", true, PickupPermission.MayPickUp),
        })
        {
            var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = user.DisplayName!, UserId = user.Id, CreatedAtUtc = now };
            db.Add(contact);
            db.Add(new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = contact.Id,
                Relationship = relationship, IsGuardian = guardian, Pickup = pickup, CreatedAtUtc = now,
            });
        }
        await db.SaveChangesAsync();
        return place;
    }

    private static ClaimsPrincipal Staff(Place place, Role role, string? name = null) =>
        SignedInDatabase.Person(place.Organisation.Id, role, role is Role.Owner ? null : place.Centre.Id, name);

    private static ClaimsPrincipal Parent(Place place, AlagaUser user)
    {
        var person = SignedInDatabase.Person(place.Organisation.Id, Role.Parent, centreId: null, user.DisplayName);
        var identity = (ClaimsIdentity)person.Identity!;
        identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
        return person;
    }

    private MedicationService MedicationsFor(ClaimsPrincipal user)
    {
        var database = new SignedInDatabase(fixture, user);
        var currentUser = new CurrentUser { User = user };
        var children = new ChildrenService(database, currentUser, TimeProvider.System, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        return new MedicationService(database, currentUser, TimeProvider.System, new FamilyService(database, currentUser, children, Links, TimeProvider.System));
    }

    private static MedicationAuthorizationInput Amoxicillin() =>
        new("  Amoxicillin 250 mg/5 mL ", "5 mL", [new TimeOnly(13, 30), new TimeOnly(9, 0)], "With food", Today, Today.AddDays(6));

    [Fact]
    public async Task AGuardianAuthorizes_StaffSeeIt_ADirectorEndsIt_AndEachStepIsAudited()
    {
        var place = await SavedPlaceAsync("Medication authorized");
        var ana = MedicationsFor(Parent(place, place.Ana));
        Assert.Empty((await ana.ForFamilyAsync(place.Maya.Id))!.Authorizations);

        Assert.Null(await ana.AuthorizeAsync(place.Maya.Id, Amoxicillin(), " Ana Santos ", authorizes: true));
        // Next week's, for later.
        Assert.Null(await ana.AuthorizeAsync(place.Maya.Id,
            new MedicationAuthorizationInput("Salbutamol inhaler", "2 puffs", [new TimeOnly(12, 0)], null, Today.AddDays(7), Today.AddDays(7)), "Ana Santos", true));

        var family = (await ana.ForFamilyAsync(place.Maya.Id))!;
        Assert.Equal(("Maya", $"Medication authorized centre", Today), (family.ChildName, family.CentreName, family.Today));
        Assert.Equal(["Amoxicillin 250 mg/5 mL", "Salbutamol inhaler"], family.Authorizations.Select(m => m.Medication));
        var amoxicillin = family.Authorizations[0];
        Assert.Equal(("5 mL at 9:00 AM and 1:30 PM", "With food", "Ana Santos (Mother)", MedicationState.Current),
            (amoxicillin.ScheduleText, amoxicillin.Instructions, amoxicillin.AuthorizedByText, amoxicillin.StateOn(Today)));
        Assert.Equal(MedicationState.Upcoming, family.Authorizations[1].StateOn(Today));

        // Stored as signed, in the centre's local times.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var stored = await db.MedicationAuthorizations.SingleAsync(m => m.Id == amoxicillin.Id);
            Assert.Equal((place.Centre.Id, "09:00,13:30", "Ana Santos", "Mother", place.Ana.Id),
                (stored.CentreId, stored.Times, stored.AuthorizedByName, stored.AuthorizedByRelationship, stored.AuthorizedByUserId));
            Assert.NotNull(stored.AuthorizedByContactId);
        }

        // An educator reads it but can't end it.
        var educator = MedicationsFor(Staff(place, Role.Educator));
        var seen = (await educator.ForChildAsync(place.Maya.Id))!;
        Assert.False(seen.CanEnd);
        Assert.Equal(family.Authorizations.Select(m => m.Id), seen.Authorizations.Select(m => m.Id));
        Assert.Equal(MedicationService.OnlyManagers, await educator.EndAsync(amoxicillin.Id));

        var dana = Staff(place, Role.Director, "Dana Director");
        var director = MedicationsFor(dana);
        Assert.True((await director.ForChildAsync(place.Maya.Id))!.CanEnd);
        Assert.Null(await director.EndAsync(amoxicillin.Id));
        // Ending again changes nothing.
        Assert.Null(await director.EndAsync(amoxicillin.Id));
        var ended = (await ana.ForFamilyAsync(place.Maya.Id))!.Authorizations.Single(m => m.Id == amoxicillin.Id);
        Assert.Equal((MedicationState.Ended, "Dana Director"), (ended.StateOn(Today), ended.EndedByName));
        // Ended ones come after the one still to start.
        Assert.Equal(["Salbutamol inhaler", "Amoxicillin 250 mg/5 mL"], (await director.ForChildAsync(place.Maya.Id))!.Authorizations.Select(m => m.Medication));

        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, dana), new CurrentUser { User = dana }).PageAsync(null);
        var medication = lines.Where(l => l.Summary.Contains("Amoxicillin", StringComparison.Ordinal)).ToList();
        Assert.Equal(
            ["Medication authorization ended: Maya Santos, Amoxicillin 250 mg/5 mL", "Medication authorized: Maya Santos, Amoxicillin 250 mg/5 mL"],
            medication.Select(l => l.Summary));
        Assert.Contains("How much and when: 5 mL at 9:00 AM and 1:30 PM", medication[1].Details);
        Assert.Contains("Authorized by: Ana Santos (Mother)", medication[1].Details);
        Assert.Equal("Dana Director", medication[0].Who);
    }

    [Fact]
    public async Task OnlyAGuardianWhoMayPickUp_Authorizes_WithTheirNameAndTheTick_AndAValidSchedule()
    {
        var place = await SavedPlaceAsync("Medication refused");
        const string NotYours = "That child's medication isn't yours to authorize.";
        foreach (var user in new[] { place.Daniel, place.Bea, place.Tunde })
        {
            var refused = MedicationsFor(Parent(place, user));
            Assert.Equal(NotYours, await refused.AuthorizeAsync(place.Maya.Id, Amoxicillin(), user.DisplayName, true));
            Assert.Null(await refused.ForFamilyAsync(place.Maya.Id));
        }
        // Staff don't authorize for the family.
        Assert.Equal(NotYours, await MedicationsFor(Staff(place, Role.Director)).AuthorizeAsync(place.Maya.Id, Amoxicillin(), "Dana", true));

        var ana = MedicationsFor(Parent(place, place.Ana));
        Assert.Equal("Type your full name to sign.", await ana.AuthorizeAsync(place.Maya.Id, Amoxicillin(), "  ", true));
        Assert.Equal("Tick the box to say you authorize the centre to give it.", await ana.AuthorizeAsync(place.Maya.Id, Amoxicillin(), "Ana Santos", false));
        Assert.Equal("Give at least one time of day to give it.", await ana.AuthorizeAsync(place.Maya.Id, Amoxicillin() with { Times = [] }, "Ana Santos", true));
        Assert.Equal("The first day can't be in the past.",
            await ana.AuthorizeAsync(place.Maya.Id, Amoxicillin() with { StartsOn = Today.AddDays(-1) }, "Ana Santos", true));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal(0, await db.MedicationAuthorizations.CountAsync(m => m.ChildId == place.Maya.Id));
    }

    [Fact]
    public async Task AnAuthorization_IsNeverChangedOrDeleted_EvenInTheDatabase_OnlyEndedOnce()
    {
        var place = await SavedPlaceAsync("Medication kept");
        var ana = MedicationsFor(Parent(place, place.Ana));
        Assert.Null(await ana.AuthorizeAsync(place.Maya.Id, Amoxicillin(), "Ana Santos", true));
        var id = (await ana.ForFamilyAsync(place.Maya.Id))!.Authorizations.Single().Id;

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        async Task<string> RefusedAsync(FormattableString sql) =>
            (await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync(sql))).Message;

        Assert.Contains("can't be changed, only ended", await RefusedAsync($"UPDATE MedicationAuthorizations SET Amount = N'10 mL' WHERE Id = {id}"));
        // A change of letter case is a change too.
        Assert.Contains("can't be changed, only ended", await RefusedAsync($"UPDATE MedicationAuthorizations SET Medication = UPPER(Medication) WHERE Id = {id}"));
        Assert.Contains("can't be changed, only ended", await RefusedAsync($"UPDATE MedicationAuthorizations SET Times = N'09:00' WHERE Id = {id}"));
        Assert.Contains("can't be changed, only ended", await RefusedAsync($"UPDATE MedicationAuthorizations SET EndsOn = DATEADD(day, 30, EndsOn) WHERE Id = {id}"));
        Assert.Contains("can't be deleted", await RefusedAsync($"DELETE FROM MedicationAuthorizations WHERE Id = {id}"));
        // An end needs who ended it.
        Assert.Contains("CK_MedicationAuthorizations_Ended",
            await RefusedAsync($"UPDATE MedicationAuthorizations SET EndedAtUtc = SYSDATETIMEOFFSET() WHERE Id = {id}"));

        Assert.Equal(1, await db.Database.ExecuteSqlAsync(
            $"UPDATE MedicationAuthorizations SET EndedAtUtc = SYSDATETIMEOFFSET(), EndedByName = N'Dana Director' WHERE Id = {id}"));
        Assert.Contains("An ended medication authorization can't be changed",
            await RefusedAsync($"UPDATE MedicationAuthorizations SET EndedAtUtc = NULL, EndedByName = NULL WHERE Id = {id}"));

        var stored = await db.MedicationAuthorizations.AsNoTracking().SingleAsync(m => m.Id == id);
        Assert.Equal(("Amoxicillin 250 mg/5 mL", "5 mL", "09:00,13:30", "Dana Director"), (stored.Medication, stored.Amount, stored.Times, stored.EndedByName));

        // Written past the service with no times, the database's own check refuses it.
        db.MedicationAuthorizations.Add(new MedicationAuthorization
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ChildId = place.Maya.Id,
            Medication = "Ibuprofen", Amount = "2.5 mL", Times = "", StartsOn = Today, EndsOn = Today,
            AuthorizedAtUtc = DateTimeOffset.UtcNow, AuthorizedByName = "Ana Santos",
        });
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_MedicationAuthorizations_Times", error.InnerException!.Message);
    }

    [Fact]
    public async Task AnotherOrganisation_SeesAndWritesNoneOfIt()
    {
        var place = await SavedPlaceAsync("Medication ours");
        var other = await SavedPlaceAsync("Medication theirs");
        Assert.Null(await MedicationsFor(Parent(place, place.Ana)).AuthorizeAsync(place.Maya.Id, Amoxicillin(), "Ana Santos", true));
        var id = (await MedicationsFor(Parent(place, place.Ana)).ForFamilyAsync(place.Maya.Id))!.Authorizations.Single().Id;

        var outsider = MedicationsFor(Staff(other, Role.Director));
        Assert.Null(await outsider.ForChildAsync(place.Maya.Id));
        Assert.Equal(MedicationService.NotFound, await outsider.EndAsync(id));
        // Ana's account, signed in to the other organisation, isn't Maya's guardian there.
        var anaElsewhere = SignedInDatabase.Person(other.Organisation.Id, Role.Parent, null, "Ana Santos");
        var identity = (ClaimsIdentity)anaElsewhere.Identity!;
        identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, place.Ana.Id.ToString()));
        Assert.Null(await MedicationsFor(anaElsewhere).ForFamilyAsync(place.Maya.Id));

        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await theirs.MedicationAuthorizations.IgnoreQueryFilters().CountAsync(m => m.Id == id));
        Assert.Equal(0, await theirs.Database.ExecuteSqlAsync(
            $"UPDATE MedicationAuthorizations SET EndedAtUtc = SYSDATETIMEOFFSET(), EndedByName = N'Outsider' WHERE Id = {id}"));
        await using var ours = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Null((await ours.MedicationAuthorizations.SingleAsync(m => m.Id == id)).EndedAtUtc);
    }
}
