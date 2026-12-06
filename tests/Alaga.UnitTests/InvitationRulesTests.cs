using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Web.Identity;

namespace Alaga.UnitTests;

/// <summary>Milestone 0.2, task 7b: who may invite whom, and to where.</summary>
public class InvitationRulesTests
{
    private static readonly Guid OwnCentre = new("33333333-3333-4333-8333-333333333333");
    private static readonly Guid OtherCentre = new("55555555-5555-4555-8555-555555555555");

    private static ClaimsPrincipal As(Role role, Guid? centreId = null) =>
        new(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(role, centreId))],
            authenticationType: "Identity.Application"));

    [Theory]
    [InlineData(Role.Educator)]
    [InlineData(Role.Parent)]
    [InlineData(Role.Director)]
    public void Owner_InvitesCentreRoles_ToAnyCentre(Role role)
    {
        Assert.Null(InvitationRules.Refusal(As(Role.Owner), role, OtherCentre));
    }

    [Theory]
    [InlineData(Role.Owner)]
    [InlineData(Role.BillingAdmin)]
    public void Owner_InvitesOrganisationRoles_WithoutACentre(Role role)
    {
        Assert.Null(InvitationRules.Refusal(As(Role.Owner), role, null));
        Assert.NotNull(InvitationRules.Refusal(As(Role.Owner), role, OwnCentre));
    }

    [Fact]
    public void CentreRoles_NeedACentre()
    {
        Assert.Equal("Choose the centre this person will be educator at.", InvitationRules.Refusal(As(Role.Owner), Role.Educator, null));
    }

    [Theory]
    [InlineData(Role.Educator)]
    [InlineData(Role.Parent)]
    [InlineData(Role.Director)]
    public void Director_InvitesToTheirOwnCentre(Role role)
    {
        Assert.Null(InvitationRules.Refusal(As(Role.Director, OwnCentre), role, OwnCentre));
    }

    [Fact]
    public void Director_CantInviteToAnotherCentre()
    {
        Assert.Equal(
            "You can only invite people to a centre you look after.",
            InvitationRules.Refusal(As(Role.Director, OwnCentre), Role.Educator, OtherCentre));
    }

    [Theory]
    [InlineData(Role.Owner)]
    [InlineData(Role.BillingAdmin)]
    [InlineData(Role.RegionalManager)]
    public void Director_CantInviteOrganisationRoles(Role role)
    {
        Assert.NotNull(InvitationRules.Refusal(As(Role.Director, OwnCentre), role, null));
        Assert.DoesNotContain(role, InvitationRules.RolesFor(As(Role.Director, OwnCentre)));
    }

    [Theory]
    [InlineData(Role.Educator)]
    [InlineData(Role.Parent)]
    [InlineData(Role.BillingAdmin)]
    public void OtherRoles_CantInviteAnyone(Role inviter)
    {
        var user = As(inviter, inviter == Role.BillingAdmin ? null : OwnCentre);

        Assert.Empty(InvitationRules.RolesFor(user));
        Assert.NotNull(InvitationRules.Refusal(user, Role.Parent, OwnCentre));
    }

    // Milestone 4.3, task 1: regional managers.
    private static readonly Guid ThirdCentre = new("77777777-7777-4777-8777-777777777777");

    private static ClaimsPrincipal RegionalManager(params Guid[] centres) =>
        new(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
             .. centres.Select(c => new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(Role.RegionalManager, c)))],
            authenticationType: "Identity.Application"));

    [Fact]
    public void Owner_InvitesARegionalManager_ToEachOfTheirCentres_NotTheWholeOrganisation()
    {
        Assert.Contains(Role.RegionalManager, InvitationRules.RolesFor(As(Role.Owner)));
        Assert.Null(InvitationRules.Refusal(As(Role.Owner), Role.RegionalManager, OwnCentre));
        Assert.Equal("Choose the centre this person will be regional manager at.", InvitationRules.Refusal(As(Role.Owner), Role.RegionalManager, null));
    }

    [Fact]
    public void ARegionalManager_InvitesCentreStaff_AtTheirCentresOnly()
    {
        var manager = RegionalManager(OwnCentre, OtherCentre);

        Assert.Equal([Role.Educator, Role.Parent, Role.Director], InvitationRules.RolesFor(manager));
        Assert.Equal(new HashSet<Guid> { OwnCentre, OtherCentre }, InvitationRules.CentresFor(manager));
        Assert.Null(InvitationRules.Refusal(manager, Role.Director, OtherCentre));
        Assert.Equal("You can only invite people to a centre you look after.", InvitationRules.Refusal(manager, Role.Educator, ThirdCentre));
        Assert.NotNull(InvitationRules.Refusal(manager, Role.RegionalManager, OwnCentre));
        Assert.NotNull(InvitationRules.Refusal(manager, Role.Owner, null));
    }

    [Fact]
    public void ARegionalManager_SeesTheAuditLogOfTheirCentres()
    {
        Assert.Equal(new HashSet<Guid> { OwnCentre, OtherCentre }, Alaga.Web.Auditing.AuditLogAccess.CentresFor(RegionalManager(OwnCentre, OtherCentre)));
    }

    [Theory]
    [InlineData(new string[0], "")]
    [InlineData(new[] { "Maple" }, "Maple")]
    [InlineData(new[] { "Maple", "Oak" }, "Maple and Oak")]
    [InlineData(new[] { "Maple", "Oak", "Pine" }, "Maple, Oak and Pine")]
    public void CentreNames_AreListedInWords(string[] names, string expected)
    {
        Assert.Equal(expected, RoleNames.List(names));
    }

    [Fact]
    public void Invitations_WorkForSevenDays()
    {
        Assert.Equal(TimeSpan.FromDays(7), new InvitationTokenProviderOptions().TokenLifespan);
        Assert.Equal(InvitationTokenProvider.ProviderName, new InvitationTokenProviderOptions().Name);
    }
}
