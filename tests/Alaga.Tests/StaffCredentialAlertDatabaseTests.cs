using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Identity;
using Alaga.Web.Staff;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.3, task 2: the alerts for staff credentials, against SQL Server. At a centre on
/// December 7, 2026: Grace's first aid expires in 30 days (due soon), Jordan has nothing on file
/// (missing), Priya is up to date, and Sam, who left, isn't flagged. The director sees Jordan first,
/// then Grace; an educator, another centre's director and another organisation see none of them.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class StaffCredentialAlertDatabaseTests(AspireAppFixture fixture)
{
    private sealed record Place(Organisation Organisation, Centre Centre, Centre West, StaffMember Grace, StaffMember Jordan, StaffMember Priya, StaffMember Sam);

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
        StaffMember Member(string fullName, DateOnly? endDate = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = fullName, Kind = StaffKind.Employee,
            StartDate = new DateOnly(2024, 1, 8), EndDate = endDate, CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, west, Member("Grace Mensah"), Member("Jordan Lee"), Member("Priya Patel"), Member("Sam Rivera", Today.AddDays(-10)));
        StaffCredential Credential(StaffMember member, StaffCredentialKind kind, DateOnly issued, DateOnly? expires = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, StaffMemberId = member.Id, Kind = kind, IssuedOn = issued, ExpiresOn = expires,
            RecordedAtUtc = now, RecordedByName = "Dana Director",
        };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west, place.Grace, place.Jordan, place.Priya, place.Sam);
        db.StaffCredentials.AddRange(
            Credential(place.Grace, StaffCredentialKind.FirstAid, new(2024, 1, 6), Today.AddDays(30)),
            Credential(place.Grace, StaffCredentialKind.VulnerableSectorCheck, Today.AddDays(-60)),
            Credential(place.Priya, StaffCredentialKind.FirstAid, new(2025, 6, 1), new(2028, 6, 1)),
            Credential(place.Priya, StaffCredentialKind.VulnerableSectorCheck, Today.AddDays(-60)));
        await db.SaveChangesAsync();
        return place;
    }

    private StaffCredentialService Credentials(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new FixedTime(Now));

    [Fact]
    public async Task TheDirector_IsAlerted_ToMissingAndSoonDueCredentials_OfCurrentStaff()
    {
        var place = await SavedPlaceAsync("Credential alerts");
        var alerts = (await Credentials(SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Centre.Id))
            .AlertsAsync()).Where(a => a.CentreId == place.Centre.Id).ToList();

        Assert.Equal(["Jordan Lee", "Grace Mensah"], alerts.Select(a => a.FullName));
        Assert.Equal(["First aid: missing", "Vulnerable sector check: missing"], alerts[0].Flagged.Select(f => f.Flag));
        Assert.True(alerts[0].IsUrgent);
        Assert.Equal(["First aid: due January 6, 2027"], alerts[1].Flagged.Select(f => f.Flag));
        Assert.False(alerts[1].IsUrgent);

        // A day later the certificate is still due soon; 31 days on it has expired.
        var later = new StaffCredentialService(
            new SignedInDatabase(fixture, SignedInDatabase.Person(place.Organisation.Id, Role.Owner, null)),
            new CurrentUser { User = SignedInDatabase.Person(place.Organisation.Id, Role.Owner, null) }, new FixedTime(Now.AddDays(31)));
        Assert.Equal(["First aid: overdue"], (await later.AlertsAsync()).Single(a => a.FullName == "Grace Mensah").Flagged.Select(f => f.Flag));
    }

    [Fact]
    public async Task AnEducator_AnotherCentresDirector_AndAnotherOrganisation_GetNoAlerts()
    {
        var place = await SavedPlaceAsync("Credential alerts guarded");
        var other = await SavedPlaceAsync("Credential alerts elsewhere");
        foreach (var outsider in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Owner, null),
        })
        {
            Assert.DoesNotContain(await Credentials(outsider).AlertsAsync(), a => a.CentreId == place.Centre.Id);
        }
    }
}
