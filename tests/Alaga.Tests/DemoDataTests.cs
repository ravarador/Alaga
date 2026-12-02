using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Alaga.Data.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 0.2, task 2: a fresh development database starts with the demo organisation,
/// its centre and one test login per role, and adding them again changes nothing.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class DemoDataTests(AspireAppFixture fixture)
{
    private static readonly string[] DemoEmails = DemoData.Logins.Select(l => l.Email).ToArray();

    /// <summary>The same services the migration service uses for seeding, pointed at the test database.</summary>
    private async Task<ServiceProvider> CreateServicesAsync()
    {
        var connectionString = await fixture.App.GetConnectionStringAsync(AlagaDbContext.ConnectionName);
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddAlagaIdentitySchema()
            .AddSingleton<ITenantContext>(new FixedTenantContext(TenantScope.System))
            .AddSingleton<IAuditActor>(FixedAuditActor.System)
            .AddDbContext<AlagaDbContext>(options => options.UseSqlServer(connectionString))
            .AddScoped<DemoDataSeeder>();
        services.AddIdentityCore<AlagaUser>().AddEntityFrameworkStores<AlagaDbContext>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task FreshStart_HasDemoOrganisationAndCentre()
    {
        await using var services = await CreateServicesAsync();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();

        var centre = await db.Centres.Include(c => c.Organisation).SingleAsync(c => c.Id == DemoData.CentreId);

        Assert.Equal(DemoData.CentreName, centre.Name);
        Assert.Equal(DemoData.OrganisationId, centre.OrganisationId);
        Assert.Equal(DemoData.OrganisationName, centre.Organisation.Name);
    }

    [Theory]
    [InlineData("owner@demo.alaga.test", Role.Owner, false)]
    [InlineData("director@demo.alaga.test", Role.Director, true)]
    [InlineData("educator@demo.alaga.test", Role.Educator, true)]
    [InlineData("billing@demo.alaga.test", Role.BillingAdmin, false)]
    [InlineData("parent@demo.alaga.test", Role.Parent, true)]
    public async Task FreshStart_HasTestLogin(string email, Role role, bool forDemoCentre)
    {
        await using var services = await CreateServicesAsync();
        using var scope = services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();

        var user = await userManager.FindByEmailAsync(email);

        Assert.NotNull(user);
        Assert.True(user.EmailConfirmed);
        Assert.True(await userManager.CheckPasswordAsync(user, DemoData.Password), "The demo password should sign this login in.");
        Assert.False(await userManager.CheckPasswordAsync(user, "wrong-password"));

        var assignment = Assert.Single(await db.RoleAssignments.Where(r => r.UserId == user.Id).ToListAsync());
        Assert.Equal(role, assignment.Role);
        Assert.Equal(DemoData.OrganisationId, assignment.OrganisationId);
        Assert.Equal(forDemoCentre ? DemoData.CentreId : null, assignment.CentreId);
    }

    [Fact]
    public async Task FreshStart_HasSecondOrganisationWithItsOwnOwner()
    {
        await using var services = await CreateServicesAsync();
        using var scope = services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();

        var centre = await db.Centres.Include(c => c.Organisation).SingleAsync(c => c.Id == DemoData.SecondCentreId);
        var owner = await userManager.FindByEmailAsync("owner@maple.alaga.test");

        Assert.Equal(DemoData.SecondOrganisationName, centre.Organisation.Name);
        Assert.NotNull(owner);
        var assignment = Assert.Single(await db.RoleAssignments.Where(r => r.UserId == owner.Id).ToListAsync());
        Assert.Equal(Role.Owner, assignment.Role);
        Assert.Equal(DemoData.SecondOrganisationId, assignment.OrganisationId);
        Assert.Null(assignment.CentreId);
    }

    [Fact]
    public async Task MembershipReader_ReturnsOnlyThatPersonsRoles()
    {
        await using var services = await CreateServicesAsync();
        using var scope = services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        var director = await userManager.FindByEmailAsync("director@demo.alaga.test");
        Assert.NotNull(director);
        var reader = new MembershipReader(scope.ServiceProvider.GetRequiredService<DbContextOptions<AlagaDbContext>>());

        var membership = Assert.Single(await reader.ForUserAsync(director.Id));

        Assert.Equal(new Membership(DemoData.OrganisationId, DemoData.OrganisationName, Role.Director, DemoData.CentreId, DemoData.CentreName), membership);
        Assert.Empty(await reader.ForUserAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task SeedingAgain_AddsNothing()
    {
        await using var services = await CreateServicesAsync();

        var before = await CountAsync(services);
        using (var scope = services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
        }
        var after = await CountAsync(services);

        Assert.Equal((1, 1, 5, 5), before);
        Assert.Equal(before, after);
    }

    private static async Task<(int Organisations, int Centres, int Users, int Roles)> CountAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AlagaDbContext>();
        var demoUsers = db.Users.Where(u => DemoEmails.Contains(u.Email!));
        return (
            await db.Organisations.CountAsync(o => o.Id == DemoData.OrganisationId),
            await db.Centres.CountAsync(c => c.Id == DemoData.CentreId),
            await demoUsers.CountAsync(),
            await db.RoleAssignments.CountAsync(r => demoUsers.Any(u => u.Id == r.UserId)));
    }
}
