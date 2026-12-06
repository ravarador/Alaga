using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.6, task 3: immunization records and exemptions against SQL Server. The centre's
/// managers record what they received; the latest record stands and earlier ones are kept, and the
/// database refuses to change or delete one; the children list flags a child with no record or an
/// overdue one; staff who don't manage the centre, and another organisation, can't record one.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ImmunizationDatabaseTests(AspireAppFixture fixture)
{
    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    private sealed record Place(Organisation Organisation, Centre Centre, Child Ava, Child Ben, Child Cal);

    /// <summary>A centre with Ava and Ben, who have started, and Cal, who starts in two weeks; none has a record.</summary>
    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var room = new Room { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees", AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now };
        Child NewChild(string first, DateOnly? start) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id, FirstName = first, LastName = "Test",
            DateOfBirth = today.AddMonths(-20), StartDate = start, CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, NewChild("Ava", null), NewChild("Ben", today.AddMonths(-2)), NewChild("Cal", today.AddDays(14)));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, room, place.Ava, place.Ben, place.Cal);
        await db.SaveChangesAsync();
        return place;
    }

    private ChildrenService Children(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, Links, new FileSystemPhotoStore(Path.GetTempPath()));

    private static ClaimsPrincipal Director(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Dana Director");

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);

    [Fact]
    public async Task TheChildrenList_FlagsWhoNeedsARecord_UntilOneIsRecorded()
    {
        var place = await SavedPlaceAsync("Immunization list");
        var director = Children(Director(place));
        Dictionary<string, string?> Flags(IReadOnlyList<CentreChildren> centres) => centres.Single(c => c.CentreId == place.Centre.Id).Rooms
            .SelectMany(r => r.Children).ToDictionary(c => c.DisplayName, c => c.Immunization?.Flag);

        Assert.Equal(new Dictionary<string, string?>
        {
            ["Ava Test"] = "No immunization record", ["Ben Test"] = "No immunization record", ["Cal Test"] = "Immunization record due soon",
        }, Flags(await director.LoadListAsync()));

        Assert.Empty(await director.RecordImmunizationAsync(place.Ava.Id, ImmunizationStatus.Record, Today.AddDays(-200), Today.AddDays(-1), "Yellow card"));
        Assert.Empty(await director.RecordImmunizationAsync(place.Ben.Id, ImmunizationStatus.MedicalExemption, Today, null, null));
        Assert.Empty(await director.RecordImmunizationAsync(place.Cal.Id, ImmunizationStatus.Record, Today, Today.AddDays(120), null));
        Assert.Equal(new Dictionary<string, string?>
        {
            ["Ava Test"] = "Immunization record overdue", ["Ben Test"] = null, ["Cal Test"] = null,
        }, Flags(await Children(SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id)).LoadListAsync()));

        // Ava's updated record arrives: the latest stands, and the history keeps both.
        Assert.Empty(await director.RecordImmunizationAsync(place.Ava.Id, ImmunizationStatus.Record, Today, null, null));
        var ava = await director.LoadChildAsync(place.Ava.Id);
        Assert.Equal(ImmunizationAlert.None, ava!.Immunization!.Alert);
        Assert.Equal([(Today, (DateOnly?)null, (string?)null, "Dana Director"), (Today.AddDays(-200), Today.AddDays(-1), "Yellow card", "Dana Director")],
            ava.Immunizations.Select(r => (r.ReceivedOn, r.NextDueOn, r.Note, r.RecordedByName)).ToList());
    }

    [Fact]
    public async Task OnlyTheCentresManagers_RecordOne_AndTheDatabaseKeepsItAsItWas()
    {
        var place = await SavedPlaceAsync("Immunization record");
        var educator = Children(SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id));
        await Assert.ThrowsAsync<ChildrenRefusedException>(() => educator.RecordImmunizationAsync(place.Ava.Id, ImmunizationStatus.Record, Today, null, null));

        var director = Children(Director(place));
        Assert.Equal(["The day received can't be in the future."],
            await director.RecordImmunizationAsync(place.Ava.Id, ImmunizationStatus.Record, Today.AddDays(1), null, null));
        Assert.Empty(await director.RecordImmunizationAsync(place.Ava.Id, ImmunizationStatus.ConscienceExemption, Today, null, " Notarized "));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var row = await db.ImmunizationRecords.SingleAsync(r => r.ChildId == place.Ava.Id);
        Assert.Equal((ImmunizationStatus.ConscienceExemption, "Notarized", "Dana Director"), (row.Status, row.Note, row.RecordedByName));
        var audit = await db.AuditLog.SingleAsync(e => e.EntityType == "ImmunizationRecord" && e.EntityId == row.Id.ToString());
        Assert.Equal("Dana Director", audit.ActorName);
        Assert.Equal("Immunization recorded: a child", AuditWords.Describe(audit.EntityType, audit.Action, audit.Changes, null).Summary);
        foreach (var sql in new[] { "UPDATE ImmunizationRecords SET Note = 'Changed' WHERE Id = {0}", "DELETE FROM ImmunizationRecords WHERE Id = {0}" })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, row.Id));
            Assert.Equal(51000, error.Number);
        }
        // Only a record has an update due, after the day received.
        foreach (var (status, due) in new[] { (ImmunizationStatus.MedicalExemption, Today.AddDays(30)), (ImmunizationStatus.Record, Today) })
        {
            await using var other = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
            other.ImmunizationRecords.Add(new ImmunizationRecord
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = place.Ben.Id, Status = status, ReceivedOn = Today, NextDueOn = due,
                RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Test",
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task TheDemoData_HasKaisRecordOverdue_AndSofiasExemption()
    {
        var director = Children(SignedInDatabase.Person(Alaga.Data.Demo.DemoData.OrganisationId, Role.Director, Alaga.Data.Demo.DemoData.CentreId));
        var kai = await director.LoadChildAsync(Alaga.Data.Demo.DemoData.Kai.Id);
        Assert.Equal(ImmunizationAlert.Overdue, kai!.Immunization!.Alert);
        var sofia = await director.LoadChildAsync(Alaga.Data.Demo.DemoData.Sofia.Id);
        Assert.Equal((ImmunizationAlert.None, ImmunizationStatus.MedicalExemption), (sofia!.Immunization!.Alert, sofia.Immunizations[0].Status));
        var maya = await director.LoadChildAsync(Alaga.Data.Demo.DemoData.Maya.Id);
        Assert.Equal((ImmunizationStatus.Record, "Demo data"), (maya!.Immunizations[0].Status, maya.Immunizations[0].RecordedByName));
    }

    [Fact]
    public async Task AnotherOrganisation_SeesNoRecords_AndCantRecordOneHere()
    {
        var place = await SavedPlaceAsync("Immunization guarded");
        var other = await SavedPlaceAsync("Immunization elsewhere");
        Assert.Empty(await Children(Director(place)).RecordImmunizationAsync(place.Ava.Id, ImmunizationStatus.Record, Today, null, null));

        await Assert.ThrowsAsync<ChildrenRefusedException>(() =>
            Children(Director(other)).RecordImmunizationAsync(place.Ava.Id, ImmunizationStatus.Record, Today, null, null));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await db.ImmunizationRecords.CountAsync(r => r.ChildId == place.Ava.Id));
        db.ImmunizationRecords.Add(new ImmunizationRecord
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = place.Ava.Id, Status = ImmunizationStatus.Record, ReceivedOn = Today,
            RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }
}
