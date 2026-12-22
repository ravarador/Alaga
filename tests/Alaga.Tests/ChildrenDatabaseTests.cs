using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.1, task 1: children, their contacts and health alerts save in the real SQL Server,
/// stay inside their organisation, and the database refuses links across centres and organisations.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ChildrenDatabaseTests(AspireAppFixture fixture)
{
    private sealed record Family(Organisation Organisation, Centre Centre, Room Room, Child Child, Contact Contact, ChildContact Link, HealthAlert Alert);

    private static Family NewFamily(string organisationName)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = organisationName, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{organisationName} centre", CreatedAtUtc = now };
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Toddler 1",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
        };
        var child = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
            FirstName = "Maya", LastName = "Reyes", DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Ana Reyes", Phone = "416-555-0101", CreatedAtUtc = now };
        var link = new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = contact.Id,
            Relationship = "Mother", IsGuardian = true, IsEmergencyContact = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now,
        };
        var alert = new HealthAlert
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, Kind = HealthAlertKind.Allergy,
            Name = "Peanuts", IsSevere = true, Instructions = "EpiPen in the red bag", CreatedAtUtc = now,
        };
        return new Family(organisation, centre, room, child, contact, link, alert);
    }

    private async Task SaveAsync(params Family[] families)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        foreach (var f in families)
        {
            db.AddRange(f.Organisation, f.Centre, f.Room, f.Child, f.Contact, f.Link, f.Alert);
        }

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task AChildWithContactAndAlert_SavesReadsBackAndIsAudited()
    {
        var family = NewFamily("Reyes test organisation");
        var actor = new FixedAuditActor(null, "Test director");

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System, actor))
        {
            db.AddRange(family.Organisation, family.Centre, family.Room, family.Child, family.Contact, family.Link, family.Alert);
            await db.SaveChangesAsync();
        }

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(family.Organisation.Id)))
        {
            var child = await db.Children
                .Include(c => c.Contacts).ThenInclude(l => l.Contact)
                .Include(c => c.HealthAlerts)
                .SingleAsync(c => c.Id == family.Child.Id);

            Assert.Equal("Maya Reyes", child.DisplayName);
            Assert.Equal(family.Room.Id, child.RoomId);
            var link = Assert.Single(child.Contacts);
            Assert.Equal("Ana Reyes", link.Contact.FullName);
            Assert.True(link.IsGuardian);
            Assert.Equal(PickupPermission.MayPickUp, link.Pickup);
            var alert = Assert.Single(child.HealthAlerts);
            Assert.Equal(("Peanuts", true, HealthAlertKind.Allergy), (alert.Name, alert.IsSevere, alert.Kind));

            var audited = await db.AuditLog
                .Where(e => e.OrganisationId == family.Organisation.Id && e.Action == AuditAction.Added)
                .Select(e => e.EntityType)
                .ToListAsync();
            Assert.Subset(audited.ToHashSet(), new HashSet<string> { "Child", "Contact", "ChildContact", "HealthAlert" });
            Assert.All(await db.AuditLog.Where(e => e.OrganisationId == family.Organisation.Id).ToListAsync(),
                e => Assert.Equal("Test director", e.ActorName));
        }
    }

    [Fact]
    public async Task AnotherOrganisation_SeesNoneOfTheFamily_EvenWithoutTheQueryFilter()
    {
        var a = NewFamily("Organisation A (children)");
        var b = NewFamily("Organisation B (children)");
        await SaveAsync(a, b);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(b.Organisation.Id));

        Assert.Equal([b.Child.Id], await db.Children.Where(c => c.Id == a.Child.Id || c.Id == b.Child.Id).Select(c => c.Id).ToListAsync());
        Assert.False(await db.Contacts.AnyAsync(c => c.Id == a.Contact.Id));
        Assert.False(await db.ChildContacts.AnyAsync(l => l.Id == a.Link.Id));
        Assert.False(await db.HealthAlerts.AnyAsync(h => h.Id == a.Alert.Id));

        // Row-level security still hides organisation A's rows when the query filter is skipped.
        Assert.False(await db.Children.IgnoreQueryFilters([AlagaDbContext.TenantFilter]).AnyAsync(c => c.Id == a.Child.Id));
        Assert.False(await db.Contacts.IgnoreQueryFilters([AlagaDbContext.TenantFilter]).AnyAsync(c => c.Id == a.Contact.Id));
        Assert.False(await db.ChildContacts.IgnoreQueryFilters([AlagaDbContext.TenantFilter]).AnyAsync(l => l.Id == a.Link.Id));
        Assert.False(await db.HealthAlerts.IgnoreQueryFilters([AlagaDbContext.TenantFilter]).AnyAsync(h => h.Id == a.Alert.Id));
        var rawCount = await db.Database
            .SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM HealthAlerts WHERE Id = {a.Alert.Id}")
            .SingleAsync();
        Assert.Equal(0, rawCount);
    }

    [Fact]
    public async Task SavingAChildIntoAnotherOrganisation_IsRefused()
    {
        var a = NewFamily("Organisation A (refused child)");
        var b = NewFamily("Organisation B (refused child)");
        await SaveAsync(a, b);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(b.Organisation.Id));
        db.Children.Add(new Child
        {
            Id = Guid.NewGuid(), OrganisationId = a.Organisation.Id, CentreId = a.Centre.Id,
            FirstName = "Leo", LastName = "Smith", DateOfBirth = new DateOnly(2023, 1, 2), CreatedAtUtc = DateTimeOffset.UtcNow,
        });

        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task AChildsRoomMustBeInTheChildsCentre()
    {
        var family = NewFamily("Two-centre organisation");
        await SaveAsync(family);
        var otherCentre = new Centre { Id = Guid.NewGuid(), OrganisationId = family.Organisation.Id, Name = "Second centre", CreatedAtUtc = DateTimeOffset.UtcNow };

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Centres.Add(otherCentre);
        db.Children.Add(new Child
        {
            Id = Guid.NewGuid(), OrganisationId = family.Organisation.Id, CentreId = otherCentre.Id, RoomId = family.Room.Id,
            FirstName = "Noah", LastName = "Tran", DateOfBirth = new DateOnly(2024, 2, 3), CreatedAtUtc = DateTimeOffset.UtcNow,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task AContactFromAnotherOrganisation_CantBeLinkedToAChild()
    {
        var a = NewFamily("Organisation A (link)");
        var b = NewFamily("Organisation B (link)");
        await SaveAsync(a, b);

        // System scope skips the save check, so this tests the database's own foreign key.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.ChildContacts.Add(new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = a.Organisation.Id, ChildId = a.Child.Id, ContactId = b.Contact.Id,
            Relationship = "Uncle", Pickup = PickupPermission.MayPickUp, CreatedAtUtc = DateTimeOffset.UtcNow,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task AContactIsLinkedToAChildOnce_AndAnAccountMayBeSeveralContacts()
    {
        var family = NewFamily("Uniqueness organisation");
        await SaveAsync(family);

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.ChildContacts.Add(new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = family.Organisation.Id, ChildId = family.Child.Id, ContactId = family.Contact.Id,
                Relationship = "Mother", Pickup = PickupPermission.MayPickUp, CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        var email = $"parent-{Guid.NewGuid():N}@example.test";
        var user = new AlagaUser
        {
            Id = Guid.NewGuid(), DisplayName = "Parent", UserName = email, NormalizedUserName = email.ToUpperInvariant(),
            Email = email, NormalizedEmail = email.ToUpperInvariant(), SecurityStamp = Guid.NewGuid().ToString(), CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.Users.Add(user);
            db.Contacts.Add(new Contact { Id = Guid.NewGuid(), OrganisationId = family.Organisation.Id, FullName = "Parent one", UserId = user.Id, CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            // QA BUG-004 (Ravni, 2026-12-21): the same parent added by hand to two siblings is two
            // contacts with one account, and sees both children.
            db.Contacts.Add(new Contact { Id = Guid.NewGuid(), OrganisationId = family.Organisation.Id, FullName = "Parent again", UserId = user.Id, CreatedAtUtc = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
            Assert.Equal(2, await db.Contacts.CountAsync(c => c.UserId == user.Id));
        }
    }

    [Fact]
    public async Task RemovingAChild_RemovesItsLinksAndAlerts_ButKeepsTheContact()
    {
        var family = NewFamily("Removal organisation");
        await SaveAsync(family);

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(family.Organisation.Id)))
        {
            var child = await db.Children.Include(c => c.Contacts).Include(c => c.HealthAlerts).SingleAsync(c => c.Id == family.Child.Id);
            db.Children.Remove(child);
            await db.SaveChangesAsync();
        }

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(family.Organisation.Id)))
        {
            Assert.False(await db.Children.AnyAsync(c => c.Id == family.Child.Id));
            Assert.False(await db.ChildContacts.AnyAsync(l => l.ChildId == family.Child.Id));
            Assert.False(await db.HealthAlerts.AnyAsync(h => h.ChildId == family.Child.Id));
            Assert.True(await db.Contacts.AnyAsync(c => c.Id == family.Contact.Id));

            // The removal of each row is in the audit log, so the child's record isn't lost without a trace.
            var removed = await db.AuditLog
                .Where(e => e.OrganisationId == family.Organisation.Id && e.Action == AuditAction.Deleted)
                .Select(e => e.EntityType)
                .ToListAsync();
            Assert.Equal(["Child", "ChildContact", "HealthAlert"], removed.Order());
        }
    }
}
