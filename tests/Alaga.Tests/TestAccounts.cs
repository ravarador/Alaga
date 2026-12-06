using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.AspNetCore.DataProtection;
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
        // Data protection and the invitation token let a test start an account as the site does
        // (Milestone 2.5, task 4); the keys are this test's own.
        services.AddDataProtection();
        services.AddIdentityCore<AlagaUser>().AddEntityFrameworkStores<AlagaDbContext>()
            .AddTokenProvider<Alaga.Web.Identity.InvitationTokenProvider>(Alaga.Web.Identity.InvitationTokenProvider.ProviderName);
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

    /// <summary>
    /// A new organisation of its own, with one Ontario centre and an owner, so a test can rename
    /// and add things without disturbing the demo organisations other tests read.
    /// </summary>
    public static async Task<TestOrganisation> CreateOrganisationAsync(AspireAppFixture fixture, string name)
    {
        var organisationId = Guid.NewGuid();
        var centreId = Guid.NewGuid();
        await using (var services = await ServicesAsync(fixture))
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
            db.Organisations.Add(new Organisation { Id = organisationId, Name = $"{name} Child Care", CreatedAtUtc = DateTimeOffset.UtcNow });
            db.Centres.Add(new Centre
            {
                Id = centreId,
                OrganisationId = organisationId,
                Name = $"{name} Main",
                Province = Provinces.Ontario,
                CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var ownerEmail = await CreateEducatorAsync(fixture, $"{name}-owner");
        await RemoveRolesAsync(fixture, ownerEmail, DemoData.OrganisationId);
        await AddRoleAsync(fixture, ownerEmail, Role.Owner, organisationId, centreId: null);
        return new TestOrganisation(organisationId, $"{name} Child Care", centreId, $"{name} Main", ownerEmail);
    }

    /// <summary>A new account holding one role, at a centre or (with no centre) organisation-wide.</summary>
    public static async Task<string> CreateAccountAsync(AspireAppFixture fixture, string name, Role role, Guid organisationId, Guid? centreId)
    {
        var email = await CreateEducatorAsync(fixture, name);
        await RemoveRolesAsync(fixture, email, DemoData.OrganisationId);
        await AddRoleAsync(fixture, email, role, organisationId, centreId);
        return email;
    }
}

public sealed record TestOrganisation(Guid Id, string Name, Guid CentreId, string CentreName, string OwnerEmail);
