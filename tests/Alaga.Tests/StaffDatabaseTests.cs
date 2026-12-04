using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.1, task 4: staff records save in the real SQL Server, are audited, stay inside
/// their organisation, and can't point at another organisation's centre.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class StaffDatabaseTests(AspireAppFixture fixture)
{
    private sealed record Workplace(Organisation Organisation, Centre Centre, StaffMember Member);

    private static Workplace NewWorkplace(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} centre", CreatedAtUtc = now };
        var member = new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = "Grace Mensah",
            Kind = StaffKind.Supervisor, Qualification = StaffQualification.RegisteredEarlyChildhoodEducator,
            QualificationReference = "12345", StartDate = new DateOnly(2025, 9, 2), CreatedAtUtc = now,
        };
        return new Workplace(organisation, centre, member);
    }

    private async Task SaveAsync(params Workplace[] workplaces)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        foreach (var w in workplaces)
        {
            db.AddRange(w.Organisation, w.Centre, w.Member);
        }
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task AStaffMember_SavesReadsBackAndIsAudited()
    {
        var w = NewWorkplace("Staff test organisation");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System, new FixedAuditActor(null, "Test director")))
        {
            db.AddRange(w.Organisation, w.Centre, w.Member);
            await db.SaveChangesAsync();
        }

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(w.Organisation.Id)))
        {
            var member = await db.Staff.SingleAsync(s => s.Id == w.Member.Id);
            Assert.Equal(
                ("Grace Mensah", StaffKind.Supervisor, StaffQualification.RegisteredEarlyChildhoodEducator, "12345", new DateOnly(2025, 9, 2)),
                (member.FullName, member.Kind, member.Qualification, member.QualificationReference, member.StartDate));

            var entry = await db.AuditLog.SingleAsync(e => e.OrganisationId == w.Organisation.Id && e.EntityType == "StaffMember");
            Assert.Equal((AuditAction.Added, "Test director"), (entry.Action, entry.ActorName));
            // Kinds and qualifications are stored by name, so reordering the lists never changes a record.
            Assert.Contains("\"RegisteredEarlyChildhoodEducator\"", entry.Changes);
        }
    }

    [Fact]
    public async Task AnotherOrganisation_SeesNoStaff_EvenWithoutTheQueryFilter()
    {
        var a = NewWorkplace("Organisation A (staff)");
        var b = NewWorkplace("Organisation B (staff)");
        await SaveAsync(a, b);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(b.Organisation.Id));

        Assert.Equal([b.Member.Id], await db.Staff.Where(s => s.Id == a.Member.Id || s.Id == b.Member.Id).Select(s => s.Id).ToListAsync());
        Assert.False(await db.Staff.IgnoreQueryFilters([AlagaDbContext.TenantFilter]).AnyAsync(s => s.Id == a.Member.Id));
        var rawCount = await db.Database
            .SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM Staff WHERE Id = {a.Member.Id}")
            .SingleAsync();
        Assert.Equal(0, rawCount);
    }

    [Fact]
    public async Task SavingStaffIntoAnotherOrganisation_IsRefused()
    {
        var a = NewWorkplace("Organisation A (refused staff)");
        var b = NewWorkplace("Organisation B (refused staff)");
        await SaveAsync(a, b);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(b.Organisation.Id));
        db.Staff.Add(new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = a.Organisation.Id, CentreId = a.Centre.Id, FullName = "Intruder",
            CreatedAtUtc = DateTimeOffset.UtcNow,
        });

        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task AStaffMembersCentre_MustBeInTheirOrganisation()
    {
        var a = NewWorkplace("Organisation A (staff centre)");
        var b = NewWorkplace("Organisation B (staff centre)");
        await SaveAsync(a, b);

        // System scope skips the save check, so this tests the database's own foreign key.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Staff.Add(new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = a.Organisation.Id, CentreId = b.Centre.Id, FullName = "Wrong centre",
            CreatedAtUtc = DateTimeOffset.UtcNow,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
