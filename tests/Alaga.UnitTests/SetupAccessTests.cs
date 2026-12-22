using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Identity;
using Alaga.Web.Setup;
using Microsoft.EntityFrameworkCore;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 0.3, task 5: who may change the organisation, its centres and its rooms. The
/// service checks this itself, before it touches the database, so a hidden button isn't the
/// only guard.
/// </summary>
public class SetupAccessTests
{
    private static readonly Guid CentreA = new("33333333-3333-4333-8333-333333333333");
    private static readonly Guid CentreB = new("44444444-4444-4444-8444-444444444444");

    private static ClaimsPrincipal WithRoles(params (Role Role, Guid? CentreId)[] roles) =>
        new(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                .. roles.Select(r => new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(r.Role, r.CentreId))),
            ],
            authenticationType: "Identity.Application"));

    [Fact]
    public void Owner_ManagesTheOrganisation_AndEveryCentresRooms()
    {
        var owner = WithRoles((Role.Owner, null));

        Assert.True(SetupAccess.CanManageOrganisation(owner));
        Assert.True(SetupAccess.CanManageRooms(owner, CentreA));
        Assert.True(SetupAccess.CanManageRooms(owner, CentreB));
    }

    [Fact]
    public void Director_ManagesOnlyTheirOwnCentresRooms()
    {
        var director = WithRoles((Role.Director, CentreA));

        Assert.False(SetupAccess.CanManageOrganisation(director));
        Assert.True(SetupAccess.CanManageRooms(director, CentreA));
        Assert.False(SetupAccess.CanManageRooms(director, CentreB));
        Assert.False(SetupAccess.CanSeeRooms(director, CentreB));
    }

    [Fact]
    public void Educator_SeesTheirCentresRooms_ButDoesntChangeThem()
    {
        var educator = WithRoles((Role.Educator, CentreA));

        Assert.True(SetupAccess.CanSeeRooms(educator, CentreA));
        Assert.False(SetupAccess.CanManageRooms(educator, CentreA));
        Assert.False(SetupAccess.CanSeeRooms(educator, CentreB));
    }

    [Theory]
    [InlineData(Role.BillingAdmin)]
    [InlineData(Role.Parent)]
    public void OtherRoles_NeitherSeeNorChangeRooms(Role role)
    {
        var user = WithRoles((role, role == Role.Parent ? CentreA : null));

        Assert.False(SetupAccess.CanSeeRooms(user, CentreA));
        Assert.False(SetupAccess.CanManageRooms(user, CentreA));
        Assert.False(SetupAccess.CanManageOrganisation(user));
    }

    [Fact]
    public void RegionalManager_CoversTheCentresTheirRoleNames()
    {
        var forOne = WithRoles((Role.RegionalManager, CentreA));
        var forAll = WithRoles((Role.RegionalManager, null));

        Assert.True(SetupAccess.CanManageRooms(forOne, CentreA));
        Assert.False(SetupAccess.CanManageRooms(forOne, CentreB));
        Assert.True(SetupAccess.CanManageRooms(forAll, CentreB));
        Assert.False(SetupAccess.CanManageOrganisation(forAll));
    }

    [Fact]
    public void ARoomWithNoRule_SaysSo()
    {
        var warning = Assert.Single(SetupService.WarningsFor(10, rule: null));

        Assert.Contains("No ratio rule", warning);
    }

    [Fact]
    public async Task Director_CantAddARoomToAnotherCentre_AndTheDatabaseIsntTouched()
    {
        var setup = Service(WithRoles((Role.Director, CentreA)));

        var refused = await Assert.ThrowsAsync<SetupRefusedException>(
            () => setup.AddRoomAsync(CentreB, "Toddler 2", AgeGroup.Toddler, 10));

        Assert.Equal("You can't change rooms at that centre.", refused.Message);
    }

    [Fact]
    public async Task Director_CantRenameTheOrganisation_OrAddACentre()
    {
        var setup = Service(WithRoles((Role.Director, CentreA)));

        await Assert.ThrowsAsync<SetupRefusedException>(() => setup.RenameOrganisationAsync("Taken over"));
        await Assert.ThrowsAsync<SetupRefusedException>(() => setup.AddCentreAsync("Somewhere new", Provinces.Ontario));
        await Assert.ThrowsAsync<SetupRefusedException>(() => setup.RenameCentreAsync(CentreA, "Renamed"));
        await Assert.ThrowsAsync<SetupRefusedException>(() => setup.SetCentreProvinceAsync(CentreA, Provinces.Alberta));
    }

    [Fact]
    public async Task OnlyTheOwner_SetsOpeningHours()
    {
        var setup = Service(WithRoles((Role.Director, CentreA)));

        var refused = await Assert.ThrowsAsync<SetupRefusedException>(() =>
            setup.SetCentreHoursAsync(CentreA, "America/Toronto", new TimeOnly(7, 0), new TimeOnly(18, 0), isOpen24Hours: false));

        Assert.Equal("Only the organisation's owner can change this.", refused.Message);
    }

    [Fact]
    public async Task HoursThatCantWork_AreRefused_BeforeTheDatabase()
    {
        var setup = Service(WithRoles((Role.Owner, null)));

        var refused = await Assert.ThrowsAsync<SetupRefusedException>(() =>
            setup.SetCentreHoursAsync(CentreA, "America/Toronto", new TimeOnly(18, 0), new TimeOnly(7, 0), isOpen24Hours: false));

        Assert.Equal("The closing time must be later the same day than the opening time.", refused.Message);
    }

    [Theory]
    [InlineData("", 10, "Enter a name for the room.")]
    [InlineData("   ", 10, "Enter a name for the room.")]
    [InlineData("Toddler 2", 0, "Enter the licensed capacity, from 1 to 500.")]
    [InlineData("Toddler 2", 501, "Enter the licensed capacity, from 1 to 500.")]
    public async Task BadRoomInput_IsRefused_BeforeTheDatabase(string name, int capacity, string message)
    {
        var setup = Service(WithRoles((Role.Owner, null)));

        var refused = await Assert.ThrowsAsync<SetupRefusedException>(
            () => setup.AddRoomAsync(CentreA, name, AgeGroup.Toddler, capacity));

        Assert.Equal(message, refused.Message);
    }

    [Fact]
    public async Task ANameOverTheLimit_IsRefused()
    {
        var setup = Service(WithRoles((Role.Owner, null)));

        await Assert.ThrowsAsync<SetupRefusedException>(() => setup.AddCentreAsync(new string('x', SetupService.MaxNameLength + 1), Provinces.Ontario));
    }

    private static SetupService Service(ClaimsPrincipal user) =>
        new(new NoDatabase(), new CurrentUser { User = user }, TimeProvider.System, OfferedProvinces.Default);

    /// <summary>Fails the test if the service opens the database.</summary>
    private sealed class NoDatabase : IDbContextFactory<AlagaDbContext>
    {
        public AlagaDbContext CreateDbContext() =>
            throw new InvalidOperationException("The service opened the database before refusing.");
    }
}
