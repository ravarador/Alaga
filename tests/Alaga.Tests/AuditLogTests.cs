using System.Text.Json;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 0.3, task 3: every change to an organisation's rows shows in its audit log with who
/// made it and when, in the same transaction, and the log can't be changed afterwards.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AuditLogTests(AspireAppFixture fixture)
{
    private static readonly DateTimeOffset Monday = new(2026, 11, 9, 14, 30, 0, TimeSpan.Zero);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly FixedAuditActor Maria = new(Guid.NewGuid(), "Maria Santos");

    private async Task<(Organisation Organisation, Centre Centre)> NewOrganisationAsync()
    {
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = "Audited Childcare", CreatedAtUtc = Monday };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = "Audited centre", CreatedAtUtc = Monday };

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System, FixedAuditActor.System);
        db.AddRange(organisation, centre);
        await db.SaveChangesAsync();
        return (organisation, centre);
    }

    private Task<AlagaDbContext> OpenAsMariaAsync(Guid organisationId, DateTimeOffset? at = null) =>
        fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(organisationId), Maria, new FixedTime(at ?? Monday));

    private static Room NewRoom(Centre centre, string name = "Toddler 2", int capacity = 12) => new()
    {
        Id = Guid.NewGuid(), OrganisationId = centre.OrganisationId, CentreId = centre.Id, Name = name,
        AgeGroup = AgeGroup.Toddler, LicensedCapacity = capacity, CreatedAtUtc = Monday,
    };

    private static JsonElement Change(AuditEntry entry, string property) =>
        JsonDocument.Parse(entry.Changes).RootElement.GetProperty(property);

    // Milestone 0.3 checklist: every change shows in the audit log with who made it and when.
    [Fact]
    public async Task AddingChangingAndDeletingARoom_AreEachLoggedWithWhoAndWhen()
    {
        var (organisation, centre) = await NewOrganisationAsync();
        var room = NewRoom(centre);

        await using (var db = await OpenAsMariaAsync(organisation.Id))
        {
            db.Rooms.Add(room);
            await db.SaveChangesAsync();
        }

        await using (var db = await OpenAsMariaAsync(organisation.Id, Monday.AddHours(1)))
        {
            (await db.Rooms.SingleAsync(r => r.Id == room.Id)).LicensedCapacity = 20;
            await db.SaveChangesAsync();
        }

        await using (var db = await OpenAsMariaAsync(organisation.Id, Monday.AddHours(2)))
        {
            db.Rooms.Remove(await db.Rooms.SingleAsync(r => r.Id == room.Id));
            await db.SaveChangesAsync();
        }

        await using (var db = await OpenAsMariaAsync(organisation.Id))
        {
            var log = await db.AuditLog.Where(e => e.EntityId == room.Id.ToString()).OrderBy(e => e.Id).ToListAsync();

            Assert.Equal([AuditAction.Added, AuditAction.Modified, AuditAction.Deleted], log.Select(e => e.Action));
            Assert.All(log, e =>
            {
                Assert.Equal(Maria.UserId, e.ActorUserId);
                Assert.Equal("Maria Santos", e.ActorName);
                Assert.Equal("Room", e.EntityType);
                Assert.Equal(organisation.Id, e.OrganisationId);
            });
            Assert.Equal([Monday, Monday.AddHours(1), Monday.AddHours(2)], log.Select(e => e.OccurredAtUtc));

            Assert.Equal("Toddler 2", Change(log[0], "Name").GetProperty("new").GetString());
            Assert.Equal("Toddler", Change(log[0], "AgeGroup").GetProperty("new").GetString());

            // A change records only what changed, before and after.
            var modified = JsonDocument.Parse(log[1].Changes).RootElement;
            Assert.Equal(["LicensedCapacity"], modified.EnumerateObject().Select(p => p.Name));
            Assert.Equal(12, modified.GetProperty("LicensedCapacity").GetProperty("old").GetInt32());
            Assert.Equal(20, modified.GetProperty("LicensedCapacity").GetProperty("new").GetInt32());

            Assert.Equal(20, Change(log[2], "LicensedCapacity").GetProperty("old").GetInt32());
        }
    }

    [Fact]
    public async Task OrganisationsAndCentres_AreLoggedToo()
    {
        var (organisation, centre) = await NewOrganisationAsync();

        await using var db = await OpenAsMariaAsync(organisation.Id);
        var types = await db.AuditLog.Where(e => e.OrganisationId == organisation.Id).Select(e => e.EntityType).ToListAsync();

        Assert.Equal(["Centre", "Organisation"], types.Order());
        var setUp = await db.AuditLog.FirstAsync(e => e.EntityId == centre.Id.ToString());
        Assert.Equal("Alaga system", setUp.ActorName);
        Assert.Null(setUp.ActorUserId);
    }

    [Fact]
    public async Task SavingWithoutRealChanges_LogsNothing()
    {
        var (organisation, centre) = await NewOrganisationAsync();
        var room = NewRoom(centre);
        await using (var db = await OpenAsMariaAsync(organisation.Id))
        {
            db.Rooms.Add(room);
            await db.SaveChangesAsync();
        }

        await using (var db = await OpenAsMariaAsync(organisation.Id))
        {
            var saved = await db.Rooms.SingleAsync(r => r.Id == room.Id);
            saved.LicensedCapacity = 12;
            db.Entry(saved).Property(r => r.LicensedCapacity).IsModified = true;
            await db.SaveChangesAsync();

            Assert.Equal(1, await db.AuditLog.CountAsync(e => e.EntityId == room.Id.ToString()));
        }
    }

    [Fact]
    public async Task AFailedSave_LogsNothing_AndARetryLogsOnce()
    {
        var (organisation, centre) = await NewOrganisationAsync();
        await using (var db = await OpenAsMariaAsync(organisation.Id))
        {
            db.Rooms.Add(NewRoom(centre, "Infant 1"));
            await db.SaveChangesAsync();
        }

        var duplicate = NewRoom(centre, "Infant 1");
        await using (var db = await OpenAsMariaAsync(organisation.Id))
        {
            db.Rooms.Add(duplicate);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.False(await db.AuditLog.AnyAsync(e => e.EntityId == duplicate.Id.ToString()));

            duplicate.Name = "Infant 2";
            await db.SaveChangesAsync();
            Assert.Equal(1, await db.AuditLog.CountAsync(e => e.EntityId == duplicate.Id.ToString()));
        }
    }

    [Fact]
    public async Task EachOrganisation_SeesOnlyItsOwnLog()
    {
        var (mine, _) = await NewOrganisationAsync();
        var (theirs, _) = await NewOrganisationAsync();

        await using var db = await OpenAsMariaAsync(mine.Id);

        Assert.Equal([mine.Id], await db.AuditLog.Select(e => e.OrganisationId).Distinct().ToListAsync());
        Assert.Equal(
            0,
            await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM AuditLog WHERE OrganisationId = {theirs.Id}").SingleAsync());
    }

    [Theory]
    [InlineData("UPDATE AuditLog SET ActorName = 'Someone else'")]
    [InlineData("DELETE FROM AuditLog")]
    public async Task TheDatabase_RefusesToChangeTheLog_EvenForTheSystem(string sql)
    {
        var (organisation, _) = await NewOrganisationAsync();

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var error = await Assert.ThrowsAsync<SqlException>(() =>
            db.Database.ExecuteSqlRawAsync($"{sql} WHERE OrganisationId = '{organisation.Id}'"));

        Assert.Contains("append-only", error.Message);
        Assert.Equal(2, await db.AuditLog.CountAsync(e => e.OrganisationId == organisation.Id));
    }

    [Fact]
    public async Task EfCore_RefusesToChangeTheLog()
    {
        var (organisation, _) = await NewOrganisationAsync();

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var entry = await db.AuditLog.FirstAsync(e => e.OrganisationId == organisation.Id);
        db.AuditLog.Remove(entry);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.Contains("append-only", error.Message);
    }
}
