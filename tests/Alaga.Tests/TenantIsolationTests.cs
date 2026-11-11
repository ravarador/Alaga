using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 0.3, task 2: organisations stay apart. Each test sets up two organisations, each
/// with a centre, a room and a role, then tries to read and write across them through EF Core,
/// raw SQL and a bare connection.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class TenantIsolationTests(AspireAppFixture fixture)
{
    private sealed record Tenant(Organisation Organisation, Centre Centre, Room Room, RoleAssignment Role);

    private async Task<(Tenant A, Tenant B)> SetUpTwoOrganisationsAsync()
    {
        Tenant NewTenant(string name, AlagaUser user)
        {
            var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = DateTimeOffset.UtcNow };
            var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} centre", CreatedAtUtc = DateTimeOffset.UtcNow };
            var room = new Room
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Toddler 1",
                AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = DateTimeOffset.UtcNow,
            };
            var role = new RoleAssignment
            {
                Id = Guid.NewGuid(), UserId = user.Id, Role = Role.Director, OrganisationId = organisation.Id,
                CentreId = centre.Id, CreatedAtUtc = DateTimeOffset.UtcNow,
            };
            return new Tenant(organisation, centre, room, role);
        }

        var email = $"tenant-{Guid.NewGuid():N}@example.test";
        var user = new AlagaUser
        {
            Id = Guid.NewGuid(), DisplayName = email, UserName = email, NormalizedUserName = email.ToUpperInvariant(),
            Email = email, NormalizedEmail = email.ToUpperInvariant(), SecurityStamp = Guid.NewGuid().ToString(),
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        var a = NewTenant("Organisation A", user);
        var b = NewTenant("Organisation B", user);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Users.Add(user);
        foreach (var t in new[] { a, b })
        {
            db.AddRange(t.Organisation, t.Centre, t.Room, t.Role);
        }

        await db.SaveChangesAsync();
        return (a, b);
    }

    [Fact]
    public async Task OrganisationScope_SeesOnlyItsOwnRows()
    {
        var (a, b) = await SetUpTwoOrganisationsAsync();

        foreach (var (mine, theirs) in new[] { (a, b), (b, a) })
        {
            await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(mine.Organisation.Id));

            Assert.Equal([mine.Organisation.Id], await db.Organisations.Select(o => o.Id).ToListAsync());
            Assert.Equal([mine.Centre.Id], await db.Centres.Select(c => c.Id).ToListAsync());
            Assert.Equal([mine.Room.Id], await db.Rooms.Select(r => r.Id).ToListAsync());
            Assert.Equal([mine.Role.Id], await db.RoleAssignments.Select(r => r.Id).ToListAsync());
            Assert.Null(await db.Rooms.FindAsync(theirs.Room.Id));
        }
    }

    [Fact]
    public async Task SystemScope_SeesEveryOrganisation()
    {
        var (a, b) = await SetUpTwoOrganisationsAsync();
        Guid[] ids = [a.Room.Id, b.Room.Id];

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);

        Assert.Equal(2, await db.Rooms.CountAsync(r => ids.Contains(r.Id)));
    }

    [Fact]
    public async Task NoScope_SeesNoTenantRows_ButStillSeesSharedRules()
    {
        await SetUpTwoOrganisationsAsync();

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.None);

        Assert.Equal(0, await db.Organisations.CountAsync());
        Assert.Equal(0, await db.Centres.CountAsync());
        Assert.Equal(0, await db.Rooms.CountAsync());
        Assert.Equal(0, await db.RoleAssignments.CountAsync());
        Assert.True(await db.RatioRules.AnyAsync());
    }

    [Fact]
    public async Task SkippingTheQueryFilter_DatabaseStillHidesOtherOrganisations()
    {
        var (a, b) = await SetUpTwoOrganisationsAsync();

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(a.Organisation.Id));

        // The second lock: SQL Server row-level security, with the EF Core filter switched off.
        Assert.Equal(
            [a.Organisation.Id],
            await db.Rooms.IgnoreQueryFilters([AlagaDbContext.TenantFilter]).Select(r => r.OrganisationId).Distinct().ToListAsync());
        Assert.Equal(
            0,
            await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM Rooms WHERE OrganisationId = {b.Organisation.Id}").SingleAsync());
        Assert.Equal(
            0,
            await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM Organisations WHERE Id = {b.Organisation.Id}").SingleAsync());
    }

    [Fact]
    public async Task SavingIntoAnotherOrganisation_IsRefused()
    {
        var (a, b) = await SetUpTwoOrganisationsAsync();
        var sneaky = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = b.Organisation.Id, CentreId = b.Centre.Id, Name = "Sneaky",
            AgeGroup = AgeGroup.Preschool, LicensedCapacity = 16, CreatedAtUtc = DateTimeOffset.UtcNow,
        };

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(a.Organisation.Id)))
        {
            db.Rooms.Add(sneaky);
            var error = await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
            Assert.Contains(b.Organisation.Id.ToString(), error.Message);
        }

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            Assert.False(await db.Rooms.AnyAsync(r => r.Id == sneaky.Id));
        }
    }

    [Fact]
    public async Task RawSqlInsertIntoAnotherOrganisation_IsBlockedByTheDatabase()
    {
        var (a, b) = await SetUpTwoOrganisationsAsync();

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(a.Organisation.Id));

        var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO Rooms (Id, OrganisationId, CentreId, Name, AgeGroup, LicensedCapacity, CreatedAtUtc)
            VALUES ({Guid.NewGuid()}, {b.Organisation.Id}, {b.Centre.Id}, 'Sneaky', 'Toddler', 10, SYSDATETIMEOFFSET())
            """));
        Assert.Contains("block predicate", error.Message);
    }

    [Fact]
    public async Task RawSqlUpdateOrDeleteOfAnotherOrganisation_ChangesNothing()
    {
        var (a, b) = await SetUpTwoOrganisationsAsync();

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(a.Organisation.Id)))
        {
            Assert.Equal(0, await db.Database.ExecuteSqlAsync($"UPDATE Rooms SET Name = 'Taken' WHERE Id = {b.Room.Id}"));
            Assert.Equal(0, await db.Database.ExecuteSqlAsync($"DELETE FROM RoleAssignments WHERE Id = {b.Role.Id}"));
            Assert.Equal(0, await db.Rooms.IgnoreQueryFilters([AlagaDbContext.TenantFilter]).Where(r => r.Id == b.Room.Id).ExecuteDeleteAsync());
        }

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            Assert.Equal("Toddler 1", (await db.Rooms.SingleAsync(r => r.Id == b.Room.Id)).Name);
            Assert.True(await db.RoleAssignments.AnyAsync(r => r.Id == b.Role.Id));
        }
    }

    [Fact]
    public async Task MovingARowToAnotherOrganisation_IsRefused()
    {
        var (a, b) = await SetUpTwoOrganisationsAsync();

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(a.Organisation.Id)))
        {
            // Through EF Core: the save check.
            var role = await db.RoleAssignments.SingleAsync(r => r.Id == a.Role.Id);
            role.OrganisationId = b.Organisation.Id;
            role.CentreId = null;
            await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
        }

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(a.Organisation.Id)))
        {
            // Through raw SQL: the database's block predicate.
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync(
                $"UPDATE RoleAssignments SET OrganisationId = {b.Organisation.Id}, CentreId = NULL WHERE Id = {a.Role.Id}"));
            Assert.Contains("block predicate", error.Message);
        }
    }

    [Fact]
    public async Task ScopeCantBeChangedFromSql()
    {
        var (a, _) = await SetUpTwoOrganisationsAsync();

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(a.Organisation.Id));
        await db.Database.OpenConnectionAsync();

        var error = await Assert.ThrowsAsync<SqlException>(() =>
            db.Database.ExecuteSqlRawAsync($"EXEC sp_set_session_context N'{RowLevelSecurity.SystemKey}', 1;"));
        Assert.Contains("read_only", error.Message);
        Assert.Equal(1, await db.Organisations.IgnoreQueryFilters([AlagaDbContext.TenantFilter]).CountAsync());
    }

    [Fact]
    public async Task PooledConnections_DontCarryAScopeOver()
    {
        var (a, _) = await SetUpTwoOrganisationsAsync();

        // Same connection string, one after another, so SQL Server reuses the pooled connection.
        foreach (var scope in new[] { TenantScope.System, TenantScope.ForOrganisation(a.Organisation.Id), TenantScope.None, TenantScope.System, TenantScope.None })
        {
            await using var db = await fixture.OpenDatabaseAsync(scope);
            var visible = await db.Organisations.IgnoreQueryFilters([AlagaDbContext.TenantFilter]).CountAsync();

            if (scope.IsSystem)
            {
                Assert.True(visible >= 2, $"System scope saw {visible} organisations.");
            }
            else
            {
                Assert.Equal(scope.OrganisationId is null ? 0 : 1, visible);
            }
        }
    }

    [Fact]
    public async Task ConnectionWithNoScope_SuchAsSsms_SeesNoTenantRows()
    {
        await SetUpTwoOrganisationsAsync();
        var connectionString = await fixture.App.GetConnectionStringAsync(AlagaDbContext.ConnectionName);

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        foreach (var (table, _) in RowLevelSecurity.Tables)
        {
            await using var command = new SqlCommand($"SELECT COUNT(*) FROM [{table}]", connection);
            Assert.Equal(0, (int)(await command.ExecuteScalarAsync())!);
        }
    }

    [Fact]
    public async Task SecurityPolicy_CoversEveryTenantTable()
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);

        var enabled = await db.Database
            .SqlQuery<bool>($"SELECT is_enabled AS [Value] FROM sys.security_policies WHERE name = {RowLevelSecurity.Policy}")
            .SingleAsync();
        Assert.True(enabled);

        var predicates = await db.Database
            .SqlQuery<string>(
                $"""
                SELECT OBJECT_NAME(p.target_object_id) + ' ' + p.predicate_type_desc + ISNULL(' ' + p.operation_desc, '') AS [Value]
                FROM sys.security_predicates p
                JOIN sys.security_policies s ON s.object_id = p.object_id
                WHERE s.name = {RowLevelSecurity.Policy}
                """)
            .ToListAsync();

        var expected = RowLevelSecurity.Tables
            .SelectMany(t => new[] { $"{t.Table} FILTER", $"{t.Table} BLOCK AFTER INSERT", $"{t.Table} BLOCK AFTER UPDATE" })
            .Order();
        Assert.Equal(expected, predicates.Select(p => p.Replace('_', ' ')).Order());

        // Every table with an OrganisationId column is covered, so a new tenant table can't be forgotten.
        var tablesWithOrganisation = await db.Database
            .SqlQuery<string>(
                $"""
                SELECT t.name AS [Value] FROM sys.tables t JOIN sys.columns c ON c.object_id = t.object_id
                WHERE c.name = 'OrganisationId' AND t.schema_id = SCHEMA_ID('dbo')
                """)
            .ToListAsync();
        Assert.Subset(RowLevelSecurity.Tables.Select(t => t.Table).ToHashSet(), tablesWithOrganisation.ToHashSet());
    }
}
