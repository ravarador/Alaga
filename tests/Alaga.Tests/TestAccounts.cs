using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Accounts made for one test, so a test that locks or changes an account never disturbs the
/// shared test logins other tests sign in with.
/// </summary>
public static class TestAccounts
{
    /// <summary>Identity and the database, with system scope, pointed at the test app's database.</summary>
    public static async Task<ServiceProvider> ServicesAsync(AspireAppFixture fixture)
    {
        var connectionString = await fixture.App.GetConnectionStringAsync(AlagaDbContext.ConnectionName);
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddAlagaIdentitySchema()
            .AddSingleton<ITenantContext>(new FixedTenantContext(TenantScope.System))
            .AddSingleton<IAuditActor>(FixedAuditActor.System)
            .AddDbContext<AlagaDbContext>(options => options.UseSqlServer(connectionString));
        services.AddIdentityCore<AlagaUser>().AddEntityFrameworkStores<AlagaDbContext>();
        return services.BuildServiceProvider();
    }

    /// <summary>A new account with the demo password and an educator role at the demo centre.</summary>
    public static async Task<string> CreateEducatorAsync(AspireAppFixture fixture, string name)
    {
        var email = $"{name}-{Guid.NewGuid():N}@test.alaga.test";
        await using var services = await ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();

        var user = new AlagaUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = $"Test {name}",
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        var result = await userManager.CreateAsync(user, DemoData.Password);
        Assert.True(result.Succeeded, string.Join(" ", result.Errors.Select(e => e.Description)));
        db.RoleAssignments.Add(new RoleAssignment
        {
            UserId = user.Id,
            Role = Role.Educator,
            OrganisationId = DemoData.OrganisationId,
            CentreId = DemoData.CentreId,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        return email;
    }

    /// <summary>Runs <paramref name="action"/> with the account's user and its user manager.</summary>
    public static async Task<T> WithUserAsync<T>(
        AspireAppFixture fixture, string email, Func<UserManager<AlagaUser>, AlagaUser, Task<T>> action)
    {
        await using var services = await ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);
        return await action(userManager, user);
    }

    /// <summary>Gives the account another role, for example in a second organisation.</summary>
    public static async Task AddRoleAsync(AspireAppFixture fixture, string email, Role role, Guid organisationId, Guid? centreId)
    {
        await using var services = await ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);
        db.RoleAssignments.Add(new RoleAssignment
        {
            UserId = user.Id,
            Role = role,
            OrganisationId = organisationId,
            CentreId = centreId,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Takes away every role the account holds in one organisation.</summary>
    public static async Task RemoveRolesAsync(AspireAppFixture fixture, string email, Guid organisationId)
    {
        await using var services = await ServicesAsync(fixture);
        using var scope = services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);
        db.RoleAssignments.RemoveRange(
            await db.RoleAssignments.Where(r => r.UserId == user.Id && r.OrganisationId == organisationId).ToListAsync());
        await db.SaveChangesAsync();
    }
}
