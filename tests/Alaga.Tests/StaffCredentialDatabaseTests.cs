using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;
using Alaga.Web.Staff;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.3, task 1: staff credentials against SQL Server. The director records Grace's first
/// aid certificate, vulnerable sector check and RECE registration, then a renewed certificate: the
/// newest stands, every one is listed, and each is in the audit log. Credentials can't be changed or
/// deleted, and the database refuses an expiry on a check. An educator, another centre's director and
/// another organisation can neither see nor record them; the database refuses another organisation's row.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class StaffCredentialDatabaseTests(AspireAppFixture fixture)
{
    private sealed record Place(Organisation Organisation, Centre Centre, Centre West, StaffMember Grace);

    /// <summary>December 7, 2026, 10:00 in Toronto.</summary>
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);

    private static readonly DateOnly Today = new(2026, 12, 7);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now };
        var grace = new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = "Grace Mensah", Kind = StaffKind.Employee,
            Qualification = StaffQualification.RegisteredEarlyChildhoodEducator, StartDate = new DateOnly(2024, 1, 8), CreatedAtUtc = now,
        };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west, grace);
        await db.SaveChangesAsync();
        return new Place(organisation, centre, west, grace);
    }

    private StaffCredentialService Credentials(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new FixedTime(Now));

    private static ClaimsPrincipal Director(Place place, Guid? centreId = null) =>
        SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId ?? place.Centre.Id, "Dana Director");

    [Fact]
    public async Task TheDirector_RecordsCredentials_AndTheNewestStands()
    {
        var place = await SavedPlaceAsync("Credentials recorded");
        var director = Credentials(Director(place));

        var empty = (await director.ForAsync(place.Grace.Id))!;
        Assert.Equal(("Grace Mensah", Today, true), (empty.FullName, empty.Today, empty.IsCurrent));
        Assert.Equal(
            [CredentialAlert.Missing, CredentialAlert.Missing, CredentialAlert.Missing, CredentialAlert.None],
            empty.States.Select(s => s.Alert));

        Assert.Equal(["Enter the day the certificate expires, as printed on it."],
            await director.RecordAsync(place.Grace.Id, new CredentialInput(StaffCredentialKind.FirstAid, new(2024, 1, 5), null, null, null)));
        Assert.Empty(await director.RecordAsync(place.Grace.Id, new CredentialInput(StaffCredentialKind.FirstAid, new(2024, 1, 5), new(2027, 1, 5), " FA-1001 ", null)));
        Assert.Empty(await director.RecordAsync(place.Grace.Id, new CredentialInput(StaffCredentialKind.VulnerableSectorCheck, new(2023, 12, 1), null, null, " Toronto Police ")));
        Assert.Empty(await director.RecordAsync(place.Grace.Id, new CredentialInput(StaffCredentialKind.OffenceDeclaration, new(2026, 1, 10), null, null, null)));
        Assert.Empty(await director.RecordAsync(place.Grace.Id, new CredentialInput(StaffCredentialKind.EceRegistration, new(2026, 1, 15), new(2027, 6, 30), "123456", null)));

        var recorded = (await director.ForAsync(place.Grace.Id))!;
        var firstAid = recorded.States.Single(s => s.Kind == StaffCredentialKind.FirstAid);
        Assert.Equal((CredentialAlert.DueSoon, "Expires January 5, 2027.", "FA-1001", "Dana Director"),
            (firstAid.Alert, firstAid.Text, firstAid.Latest!.Reference, firstAid.Latest.RecordedByName));
        Assert.Equal("Toronto Police", recorded.States.Single(s => s.Kind == StaffCredentialKind.VulnerableSectorCheck).Latest!.Note);
        Assert.Equal(CredentialAlert.None, recorded.States.Single(s => s.Kind == StaffCredentialKind.EceRegistration).Alert);
        Assert.Equal((CredentialAlert.None, new DateOnly(2027, 1, 25)),
            (recorded.States.Single(s => s.Kind == StaffCredentialKind.OffenceDeclaration).Alert, recorded.States.Single(s => s.Kind == StaffCredentialKind.OffenceDeclaration).DueOn));

        // Renewed: the new certificate stands, and both are listed.
        Assert.Empty(await director.RecordAsync(place.Grace.Id, new CredentialInput(StaffCredentialKind.FirstAid, new(2026, 12, 5), new(2029, 12, 5), "FA-2002", null)));
        var renewed = (await director.ForAsync(place.Grace.Id))!;
        Assert.Equal((CredentialAlert.None, "Valid until December 5, 2029."),
            (renewed.States.Single(s => s.Kind == StaffCredentialKind.FirstAid).Alert, renewed.States.Single(s => s.Kind == StaffCredentialKind.FirstAid).Text));
        Assert.Equal(5, renewed.History.Count);
        Assert.Equal(2, renewed.History.Count(c => c.Kind == StaffCredentialKind.FirstAid));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var ids = renewed.History.Select(c => c.Id.ToString()).ToList();
        var audit = await db.AuditLog.Where(e => e.EntityType == "StaffCredential" && ids.Contains(e.EntityId)).ToListAsync();
        Assert.Equal(5, audit.Count);
        Assert.All(audit, e => Assert.Equal(("Dana Director", AuditAction.Added), (e.ActorName, e.Action)));
        var described = AuditWords.Describe("StaffCredential", AuditAction.Added, audit.Single(e => e.EntityId == renewed.History.Single(c => c.Reference == "FA-2002").Id.ToString()).Changes, "Grace Mensah");
        Assert.Equal("Credential recorded: Grace Mensah", described.Summary);
        Assert.Equal(["Standard first aid with infant and child CPR", "Certified on: 2026-12-05", "Expires on: 2029-12-05"], described.Details);

        // Never changed or deleted.
        var stored = await db.StaffCredentials.FirstAsync(c => c.StaffMemberId == place.Grace.Id);
        stored.Reference = "Changed";
        var change = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("can't be changed or deleted", change.InnerException!.Message);
    }

    [Fact]
    public async Task TheDatabase_RefusesAnExpiryOnACheck()
    {
        var place = await SavedPlaceAsync("Credentials shape");
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        db.StaffCredentials.Add(new StaffCredential
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, StaffMemberId = place.Grace.Id, Kind = StaffCredentialKind.VulnerableSectorCheck,
            IssuedOn = Today, ExpiresOn = Today.AddYears(5), RecordedAtUtc = Now, RecordedByName = "Dana Director",
        });
        var refused = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_StaffCredentials_ExpiresOn", ((SqlException)refused.InnerException!).Message);
    }

    [Fact]
    public async Task AnEducator_AnotherCentresDirector_AndAnotherOrganisation_CanNeitherSeeNorRecord()
    {
        var place = await SavedPlaceAsync("Credentials guarded");
        var other = await SavedPlaceAsync("Credentials elsewhere");
        Assert.Empty(await Credentials(Director(place)).RecordAsync(place.Grace.Id,
            new CredentialInput(StaffCredentialKind.VulnerableSectorCheck, new(2024, 1, 2), null, null, null)));

        foreach (var outsider in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id), Director(place, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Owner, null),
        })
        {
            var credentials = Credentials(outsider);
            Assert.Null(await credentials.ForAsync(place.Grace.Id));
            Assert.Equal([StaffCredentialService.NotFound],
                await credentials.RecordAsync(place.Grace.Id, new CredentialInput(StaffCredentialKind.FirstAid, Today, Today.AddYears(3), null, null)));
        }
        Assert.Single((await Credentials(Director(place)).ForAsync(place.Grace.Id))!.History);

        // The database itself refuses a row for another organisation, and hides this one from it.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await db.StaffCredentials.CountAsync(c => c.StaffMemberId == place.Grace.Id));
        db.StaffCredentials.Add(new StaffCredential
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, StaffMemberId = place.Grace.Id, Kind = StaffCredentialKind.OffenceDeclaration,
            IssuedOn = Today, RecordedAtUtc = Now, RecordedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }
}
