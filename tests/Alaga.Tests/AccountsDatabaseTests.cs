using Alaga.Data;
using Alaga.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 0.2, task 1: the account and role tables exist in the real SQL Server after the
/// migrations run, and the database itself enforces the scope rules.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AccountsDatabaseTests(AspireAppFixture fixture)
{
    private async Task<AlagaDbContext> OpenDatabaseAsync()
    {
        var connectionString = await fixture.App.GetConnectionStringAsync(AlagaDbContext.ConnectionName);
        var services = new ServiceCollection().AddAlagaIdentitySchema().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<AlagaDbContext>()
            .UseApplicationServiceProvider(services)
            .UseSqlServer(connectionString)
            .Options;
        return new AlagaDbContext(options);
    }

    private static Organisation NewOrganisation(string name) =>
        new() { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = DateTimeOffset.UtcNow };

    private static Centre NewCentre(Organisation organisation, string name) =>
        new() { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = name, CreatedAtUtc = DateTimeOffset.UtcNow };

    private static AlagaUser NewUser(string email) => new()
    {
        Id = Guid.NewGuid(),
        DisplayName = email,
        UserName = email,
        NormalizedUserName = email.ToUpperInvariant(),
        Email = email,
        NormalizedEmail = email.ToUpperInvariant(),
        SecurityStamp = Guid.NewGuid().ToString(),
        CreatedAtUtc = DateTimeOffset.UtcNow,
    };

    private static RoleAssignment Assign(AlagaUser user, Role role, Organisation organisation, Centre? centre = null) => new()
    {
        Id = Guid.NewGuid(),
        UserId = user.Id,
        Role = role,
        OrganisationId = organisation.Id,
        CentreId = centre?.Id,
        CreatedAtUtc = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task UserWithRolesAndPasskey_IsSavedAndReadBack()
    {
        var organisation = NewOrganisation("Sunrise Childcare");
        var centre = NewCentre(organisation, "Sunrise Main Street");
        var user = NewUser($"director-{Guid.NewGuid():N}@example.test");

        await using (var db = await OpenDatabaseAsync())
        {
            db.AddRange(organisation, centre, user);
            db.RoleAssignments.Add(Assign(user, Role.Director, organisation, centre));
            db.RoleAssignments.Add(Assign(user, Role.BillingAdmin, organisation));
            db.UserPasskeys.Add(new IdentityUserPasskey<Guid>
            {
                CredentialId = Guid.NewGuid().ToByteArray(),
                UserId = user.Id,
                Data = new IdentityPasskeyData
                {
                    Name = "Test key",
                    PublicKey = [1, 2, 3],
                    CreatedAt = DateTimeOffset.UtcNow,
                    SignCount = 0,
                    Transports = [],
                    IsUserVerified = true,
                    IsBackupEligible = false,
                    IsBackedUp = false,
                    AttestationObject = [4],
                    ClientDataJson = [5],
                },
            });
            await db.SaveChangesAsync();
        }

        await using (var db = await OpenDatabaseAsync())
        {
            var saved = await db.Users
                .Include(u => u.RoleAssignments)
                .SingleAsync(u => u.Id == user.Id);

            Assert.Equal(
                [(Role.BillingAdmin, (Guid?)null), (Role.Director, centre.Id)],
                saved.RoleAssignments.OrderBy(r => r.Role.ToString()).Select(r => (r.Role, r.CentreId)));
            Assert.Equal("Test key", (await db.UserPasskeys.SingleAsync(p => p.UserId == user.Id)).Data.Name);

            // Stored by name, so reordering the enum can never change anyone's role.
            var roleNames = await db.Database
                .SqlQuery<string>($"SELECT [Role] AS [Value] FROM RoleAssignments WHERE UserId = {user.Id}")
                .ToListAsync();
            Assert.Equal(["BillingAdmin", "Director"], roleNames.Order());
        }
    }

    [Fact]
    public async Task RoleAssignment_ForAnotherOrganisationsCentre_IsRefused()
    {
        var mine = NewOrganisation("Mine");
        var theirs = NewOrganisation("Theirs");
        var theirCentre = NewCentre(theirs, "Their centre");
        var user = NewUser($"educator-{Guid.NewGuid():N}@example.test");

        await using var db = await OpenDatabaseAsync();
        db.AddRange(mine, theirs, theirCentre, user);
        await db.SaveChangesAsync();

        // The role says "Mine" but points at a centre of "Theirs".
        db.RoleAssignments.Add(new RoleAssignment
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Role = Role.Educator,
            OrganisationId = mine.Id,
            CentreId = theirCentre.Id,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("FK_RoleAssignments_Centres_OrganisationId_CentreId", error.InnerException?.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SameRoleTwiceInOneScope_IsRefused(bool perCentre)
    {
        var organisation = NewOrganisation("Duplicates");
        var centre = NewCentre(organisation, "Duplicates centre");
        var user = NewUser($"owner-{Guid.NewGuid():N}@example.test");

        await using var db = await OpenDatabaseAsync();
        db.AddRange(organisation, centre, user);
        db.RoleAssignments.Add(Assign(user, Role.Owner, organisation, perCentre ? centre : null));
        await db.SaveChangesAsync();

        db.RoleAssignments.Add(Assign(user, Role.Owner, organisation, perCentre ? centre : null));

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains(perCentre ? "IX_RoleAssignments_PerCentre" : "IX_RoleAssignments_OrganisationWide", error.InnerException?.Message);
    }

    [Fact]
    public async Task SameRoleInTwoCentres_IsAllowed()
    {
        var organisation = NewOrganisation("Two centres");
        var first = NewCentre(organisation, "First");
        var second = NewCentre(organisation, "Second");
        var user = NewUser($"director2-{Guid.NewGuid():N}@example.test");

        await using var db = await OpenDatabaseAsync();
        db.AddRange(organisation, first, second, user);
        db.RoleAssignments.Add(Assign(user, Role.Director, organisation, first));
        db.RoleAssignments.Add(Assign(user, Role.Director, organisation, second));
        db.RoleAssignments.Add(Assign(user, Role.Director, organisation));

        await db.SaveChangesAsync();
        Assert.Equal(3, await db.RoleAssignments.CountAsync(r => r.UserId == user.Id));
    }
}
