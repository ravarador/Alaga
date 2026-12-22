using System.Security.Claims;
using Alaga.Data.Demo;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Identity;
using Alaga.Web.Setup;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.1, task 2: the setup wizard's progress against SQL Server. Each step is read from
/// the records, in order: the first centre with its hours, a room, a staff record, someone else
/// who can sign in, and a child. The demo organisation is set up, and only the owner gets progress.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class GetStartedDatabaseTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private ServiceProvider identity = null!;

    public async Task InitializeAsync() => identity = await TestAccounts.ServicesAsync(fixture);

    public async Task DisposeAsync() => await identity.DisposeAsync();

    private GetStartedService Wizard(ClaimsPrincipal user) => new(new SignedInDatabase(fixture, user), new CurrentUser { User = user });

    private SetupService Setup(ClaimsPrincipal user) => new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, OfferedProvinces.Default);

    [Fact]
    public async Task ANewOrganisation_GoesThroughTheSteps_InOrder()
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = "Wizard Org", CreatedAtUtc = now };
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.Add(organisation);
            await db.SaveChangesAsync();
        }
        var owner = SignedInDatabase.Person(organisation.Id, Role.Owner, centreId: null, "Priya Shah");
        var wizard = Wizard(owner);

        var start = (await wizard.ProgressAsync())!;
        Assert.Equal(("Wizard Org", (Guid?)null, 0, GetStartedStep.Centre as GetStartedStep?), (start.OrganisationName, start.CentreId, start.Done, start.Next));
        Assert.Equal("0 of 5 steps done", start.DoneText);

        // A centre with no hours isn't done yet.
        var centreId = await Setup(owner).AddCentreAsync("Maple Grove", Provinces.Ontario);
        var named = (await wizard.ProgressAsync())!;
        Assert.Equal((centreId, "Maple Grove", false, 0), (named.CentreId!.Value, named.CentreName, named.HoursSet, named.Done));

        await Setup(owner).SetCentreHoursAsync(centreId, "America/Toronto", new TimeOnly(7, 0), new TimeOnly(18, 0), isOpen24Hours: false);
        Assert.Equal((1, GetStartedStep.Rooms as GetStartedStep?), Step(await wizard.ProgressAsync()));

        var roomId = await Setup(owner).AddRoomAsync(centreId, "Busy Bees", AgeGroup.Toddler, 15, sleepCheckMinutes: 15);
        Assert.Equal((2, GetStartedStep.Staff as GetStartedStep?), Step(await wizard.ProgressAsync()));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(organisation.Id)))
        {
            db.Staff.Add(new StaffMember
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centreId, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = now,
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal((3, GetStartedStep.Team as GetStartedStep?), Step(await wizard.ProgressAsync()));

        // A child before the team: the steps are counted as they are, not only in order.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(organisation.Id)))
        {
            db.Children.Add(new Child
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centreId, RoomId = roomId,
                FirstName = "Maya", LastName = "Reyes", DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal((4, GetStartedStep.Team as GetStartedStep?), Step(await wizard.ProgressAsync()));

        var users = identity.CreateScope().ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        var director = new AlagaUser { UserName = $"wizard-{Guid.NewGuid():N}@test.alaga.test", DisplayName = "Dana Director", CreatedAtUtc = now };
        director.Email = director.UserName;
        Assert.True((await users.CreateAsync(director)).Succeeded);
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(organisation.Id)))
        {
            db.RoleAssignments.Add(new RoleAssignment { UserId = director.Id, Role = Role.Director, OrganisationId = organisation.Id, CentreId = centreId, CreatedAtUtc = now });
            await db.SaveChangesAsync();
        }
        var done = (await wizard.ProgressAsync())!;
        Assert.True(done.AllDone);
        Assert.Null(done.Next);
        Assert.Equal("5 of 5 steps done", done.DoneText);
    }

    [Fact]
    public async Task TheDemo_IsSetUp_AndOnlyTheOwnerGetsProgress()
    {
        var demo = await Wizard(SignedInDatabase.Person(DemoData.OrganisationId, Role.Owner, centreId: null)).ProgressAsync();

        Assert.NotNull(demo);
        Assert.True(demo.AllDone, demo.DoneText);
        Assert.Equal(DemoData.CentreName, demo.CentreName);
        Assert.Null(await Wizard(SignedInDatabase.Person(DemoData.OrganisationId, Role.Director, centreId: null)).ProgressAsync());
        Assert.Null(await Wizard(SignedInDatabase.Person(DemoData.OrganisationId, Role.Educator, DemoData.CentreId)).ProgressAsync());
    }

    private static (int Done, GetStartedStep? Next) Step(GetStartedProgress? progress) => (progress!.Done, progress.Next);
}
